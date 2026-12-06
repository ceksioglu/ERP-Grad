import argparse
import json
import os
import subprocess
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit, parse_qs
from html import escape
from locale_en import COMMON, COPY, TERMS

ROOT = Path(__file__).resolve().parent
QUERIES = {
    "overview": """
        SELECT (SELECT count(*) FROM core.employee) AS employees,
          (SELECT count(*) FROM inventory.stock_location) AS locations,
          (SELECT count(*) FROM sales.sales_order) AS sales,
          (SELECT count(*) FROM inventory.stock_movement WHERE movement_type='RECEIPT') AS receipts,
          (SELECT count(*) FROM purchasing.goods_receipt) AS p2p,
          (SELECT count(*) FROM production.production_order) AS production
    """,
    "production": """
        SELECT po.order_no, item.item_code AS product_code, item.item_name AS product_name,
               item.unit_code AS unit, po.status, po.planned_quantity, po.received_quantity,
               po.planned_start_date, po.planned_finish_date, po.actual_finish_date,
               coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                       'code', ci.item_code, 'item', ci.item_name, 'unit', ci.unit_code,
                       'required', c.required_quantity, 'issued', c.issued_quantity
                   ) ORDER BY ci.item_code)
                   FROM production.production_order_component c
                   JOIN core.item ci ON ci.item_id=c.component_item_id
                   WHERE c.production_order_id=po.production_order_id
               ), '[]'::jsonb) AS components,
               coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                       'code', ci.item_code, 'unit', ci.unit_code, 'quantity', m.quantity,
                       'kind', m.movement_type, 'day', m.moved_on, 'warehouse', loc.location_code,
                       'reference', 'MOV-' || m.movement_id
                   ) ORDER BY m.moved_on,m.movement_id)
                   FROM production.material_movement mm
                   JOIN inventory.stock_movement m USING(movement_id)
                   JOIN inventory.stock_location loc ON loc.location_id=m.location_id
                   JOIN core.item ci ON ci.item_id=mm.component_item_id
                   WHERE mm.production_order_id=po.production_order_id
               ), '[]'::jsonb) AS material_moves,
               coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                       'quantity', r.quantity, 'day', m.moved_on, 'warehouse', loc.location_code,
                       'reference', 'MOV-' || m.movement_id
                   ) ORDER BY m.moved_on,m.movement_id)
                   FROM production.production_receipt r
                   JOIN inventory.stock_movement m USING(movement_id)
                   JOIN inventory.stock_location loc ON loc.location_id=m.location_id
                   WHERE r.production_order_id=po.production_order_id
               ), '[]'::jsonb) AS finished_receipts,
               coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                       'serial', u.serial_number, 'sales_order', so.order_no,
                       'shipment', 'SHP-' || s.shipment_id,
                       'reference', 'MOV-' || m.movement_id,
                       'day', m.moved_on, 'warehouse', loc.location_code
                   ) ORDER BY m.moved_on,s.shipment_id,u.serial_number)
                   FROM production.item_unit u
                   JOIN sales.shipment s ON s.shipment_id=u.shipment_id AND s.item_id=u.item_id
                   JOIN sales.sales_order_line sl ON sl.order_line_id=s.order_line_id
                   JOIN sales.sales_order so ON so.order_id=sl.order_id
                   JOIN inventory.stock_movement m ON m.movement_id=s.movement_id
                   JOIN inventory.stock_location loc ON loc.location_id=s.location_id
                   WHERE u.production_order_id=po.production_order_id
               ), '[]'::jsonb) AS linked_shipments
        FROM production.production_order po
        JOIN core.item item USING(item_id)
        ORDER BY po.planned_start_date DESC, po.order_no LIMIT 200
    """,
    "people": """
        SELECT e.employee_no AS code, concat_ws(' ',e.first_name,e.last_name) AS name,
          p.position_title AS title, coalesce(job.status,'UNASSIGNED') AS status,
          d.department_name AS department, concat_ws(' ',boss.first_name,boss.last_name) AS supervisor,
          (SELECT count(*) FROM hr.assignment h JOIN hr.employment j USING(employment_id)
           WHERE j.employee_id=e.employee_id) AS history
        FROM core.employee e
        LEFT JOIN hr.employment job ON job.employee_id=e.employee_id AND
          CURRENT_DATE BETWEEN job.hired_on AND coalesce(job.left_on,'infinity'::date)
        LEFT JOIN hr.assignment a ON a.employment_id=job.employment_id AND
          CURRENT_DATE BETWEEN a.starts_on AND coalesce(a.ends_on,'infinity'::date)
        LEFT JOIN hr.position p ON p.position_id=a.position_id
        LEFT JOIN core.department d ON d.department_id=a.department_id
        LEFT JOIN hr.assignment sup ON sup.assignment_id=a.supervisor_assignment_id
        LEFT JOIN hr.employment sj ON sj.employment_id=sup.employment_id
        LEFT JOIN core.employee boss ON boss.employee_id=sj.employee_id
        ORDER BY e.employee_no LIMIT 200
    """,
    "history": """
        SELECT e.employee_no AS code,p.position_title AS title,d.department_name AS department,
          h.starts_on AS starts,h.ends_on AS ends,concat_ws(' ',boss.first_name,boss.last_name) AS supervisor
        FROM hr.assignment h JOIN hr.employment j USING(employment_id)
        JOIN core.employee e ON e.employee_id=j.employee_id
        JOIN core.department d ON d.department_id=h.department_id
        JOIN hr.position p ON p.position_id=h.position_id
        LEFT JOIN hr.assignment sup ON sup.assignment_id=h.supervisor_assignment_id
        LEFT JOIN hr.employment sj ON sj.employment_id=sup.employment_id
        LEFT JOIN core.employee boss ON boss.employee_id=sj.employee_id
        ORDER BY e.employee_no,h.starts_on DESC LIMIT 300
    """,
    "stock": """
        SELECT s.location_name AS location,i.item_code AS code,i.item_name AS item,
          s.location_code AS warehouse,b.quantity_on_hand AS quantity,i.unit_code AS unit
        FROM inventory.stock_balance b JOIN inventory.stock_location s USING(location_id)
        JOIN core.item i USING(item_id) ORDER BY s.location_code,i.item_code LIMIT 300
    """,
    "receipt-audit": """
        SELECT r.receipt_no AS document,l.line_no AS line,i.item_code AS code,
          l.accepted_quantity AS quantity, (m.movement_id IS NOT NULL)::int AS movements,
          'MOV-' || m.movement_id AS reference,
          CASE WHEN l.accepted_quantity=0 AND m.movement_id IS NULL THEN 'verified'
               WHEN m.movement_type='RECEIPT' AND m.quantity=l.accepted_quantity
                 AND m.item_id=l.item_id AND m.location_id=r.location_id AND m.moved_on=r.received_on
                 THEN 'verified' ELSE 'review' END AS status
        FROM purchasing.goods_receipt r JOIN purchasing.goods_receipt_line l USING(receipt_id)
        JOIN core.item i ON i.item_id=l.item_id
        LEFT JOIN inventory.stock_movement m ON m.movement_id=l.movement_id
        ORDER BY r.receipt_no,l.line_no LIMIT 300
    """,
}

def read_view(query):
    env = dict(os.environ)
    env["PGOPTIONS"] = "-c default_transaction_read_only=on -c statement_timeout=3500"
    env["PGCONNECT_TIMEOUT"] = "3"
    sql = "SELECT coalesce(json_agg(row_to_json(q)), '[]'::json) FROM (" + query + ") q;"
    result = subprocess.run(
        [os.environ.get("ERP_PSQL", "psql"), "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1",
         "-d", os.environ.get("ERP_DATABASE", "erp_grad_integrated"), "-c", sql],
        env=env, capture_output=True, text=True, check=True, timeout=5,
    )
    return json.loads(result.stdout)

class Handler(BaseHTTPRequestHandler):
    def respond(self, code, data, content_type):
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(data)

    def serve_page(self, name):
        # The name is chosen by a fixed route, never taken from the URL.
        parsed = urlsplit(self.path)
        lang = "tr" if parse_qs(parsed.query).get("lang") == ["tr"] else "en"
        source = (ROOT / (name + ".html")).read_text(encoding="utf-8")
        home = os.environ.get("ERP_PREVIEW_HOME", "")
        if name != "index":
            if lang == "en":
                import re
                replacements = dict(COPY[name])
                replacements.update(COMMON)
                pattern = re.compile("|".join(map(re.escape, sorted(replacements,key=len,reverse=True))))
                source = pattern.sub(lambda m: replacements[m.group()],source)
                source = source.replace("<script>", "<script>const translate=x=>(" +
                    json.dumps(TERMS,ensure_ascii=False) + ")[x]??x;")
            toggle = parsed.path + ("" if lang=="tr" else "?lang=tr")
            nav = '<div style="max-width:1120px;margin:14px auto;padding:0 22px;text-align:right">'
            if home:
                nav += '<a href="' + escape(home + ("?lang=tr" if lang=="tr" else ""),quote=True) + '">' + (
                    "Genel bakış" if lang=="tr" else "ERP Overview") + '</a> · '
            nav += '<a href="' + escape(toggle,quote=True) + '">' + ("English" if lang=="tr" else "Türkçe") + '</a></div>'
            source = source.replace("<main>",nav+"<main>",1)
        else:
            initial = "tr" if lang=="tr" else "en"
            source = source.replace('<html lang="tr">','<html lang="'+initial+'">').replace(
                'let language="tr"','let language="'+initial+'"')
            if parsed.path=="/production":
                source=source.replace('current="overview"', 'current="production"')
            if lang=="en":
                source=source.replace("ERP Grad | Çalışma Alanı","ERP Grad | Workspace")
            links = []
            for env, label_en, label_tr in (
                ("ERP_PREVIEW_H2R", "H2R Assignments", "H2R Atamalar"),
                ("ERP_PREVIEW_O2C", "O2C Shipments", "O2C Sevkiyat"),
                ("ERP_PREVIEW_O2C_FINANCE", "Sales Invoices, Payments & Returns", "Satış Faturaları, Ödemeler ve İadeler"),
                ("ERP_PREVIEW_SUPPLIER_INVOICE", "Supplier Invoice / Matching", "Tedarikçi Faturası / Eşleştirme"),
                ("ERP_PREVIEW_STOCK", "Receipt & Shipment", "Mal Kabulü ve Sevkiyat"),
                ("ERP_PREVIEW_GOODS_RECEIPT", "Goods Receipt", "Mal Kabulü"),
                ("ERP_PREVIEW_PRODUCTION", "Start & Complete Production", "Üretimi Başlat ve Tamamla"),
            ):
                url = os.environ.get(env)
                if url:
                    link = escape(url + ("?lang=tr" if lang == "tr" else ""), quote=True)
                    links.append('<a href="' + link + '">' + escape(label_tr if lang == "tr" else label_en) + '</a>')
            if links:
                source = source.replace(
                    '<div id="view"', '<div class="operation-links" aria-label="' +
                    ("İşlem ekranları" if lang == "tr" else "Transaction screens") + '">' +
                    "".join(links) + '</div><div id="view"', 1)
        return self.respond(200,source.encode("utf-8"),"text/html; charset=utf-8")

    def do_GET(self):
        if self.headers.get("Host") not in {f"127.0.0.1:{self.server.server_port}", f"localhost:{self.server.server_port}"}:
            return self.respond(403, b"Local access only", "text/plain; charset=utf-8")
        path = urlsplit(self.path).path
        if path in {"/", "/production"}:
            return self.serve_page("index")
        if path == "/favicon.ico":
            return self.respond(204, b"", "image/x-icon")
        key = path.removeprefix("/api/")
        if not path.startswith("/api/") or key not in QUERIES:
            return self.respond(404, b"Not found", "text/plain; charset=utf-8")
        try:
            return self.respond(200, json.dumps({"rows": read_view(QUERIES[key])},ensure_ascii=False).encode(), "application/json; charset=utf-8")
        except (subprocess.SubprocessError, OSError, ValueError):
            return self.respond(503, b'{"error":"postgres_unavailable"}', "application/json; charset=utf-8")

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=48766)
    args = parser.parse_args()
    ThreadingHTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
