from datetime import date, timedelta
from decimal import Decimal
from html import escape
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from io import StringIO
from pathlib import Path
from urllib.parse import parse_qs, urlsplit
from zoneinfo import ZoneInfo
from datetime import datetime
import csv, os, re, subprocess, time
PORT=int(os.environ.get('REPORT_PORT','57621'))
READY=f'127.0.0.1:{PORT}'
SQL=Path(__file__).with_name('weekly_sales.sql').read_text()
WEEK_ERROR='Select a Monday between 2000 and 2099 in YYYY-MM-DD format'
HEADERS=('Sipariş tarihi','Sipariş no','Para birimi','Satır sayısı','KDV hariç sipariş tutarı')
def fmt(s):
    return format(Decimal(s),',.2f').translate(str.maketrans({',':'.','.':','}))
def esc(s):
    return escape(str(s), quote=True)
def render(week, rows):
    groups={}
    for row in rows:
        cc=row['currency_code']
        groups[cc]=(row['currency_order_count'],row['currency_week_net'])
    totals=''.join(f"<span><strong>{esc(cc)}</strong> · {esc(n)} sipariş · {fmt(v)} {esc(cc)}</span>" for cc,(n,v) in groups.items())
    entries=''.join(f"<tr><td>{date.fromisoformat(row['ordered_on']):%d.%m.%Y}</td><td>{esc(row['order_no'])}</td><td>{esc(row['currency_code'])}</td><td>{esc(row['line_count'])}</td><td>{fmt(row['net_order_value'])}</td></tr>" for row in rows)
    entries=entries or '<tr><td colspan="5">Bu haftada onaylı sipariş yok.</td></tr>'
    before=week-timedelta(days=7)
    after=week+timedelta(days=7)
    headings=''.join(f'<th scope="col">{h}</th>' for h in HEADERS)
    return f"""<!doctype html><html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Haftalık Satış Siparişleri | ERP Prova</title><style>
*{{box-sizing:border-box}}body{{margin:0;background:#0b1523;color:#edf6ff;font:16px/1.5 system-ui}}main{{max-width:1050px;margin:auto;padding:3.2rem 1.25rem}}h1{{font-size:clamp(2rem,6vw,3.2rem);line-height:1.05;margin:.6rem 0}}small,strong{{color:#9af4d1}}p{{color:#bdccdb}}nav,form,section{{display:flex;align-items:center;flex-wrap:wrap;gap:.75rem;margin:1rem 0}}a,button{{color:#0b1523;background:#9af4d1;padding:.5rem .8rem;border-radius:.45rem;text-decoration:none;font:inherit;border:none}}input{{font:inherit;padding:.42rem;border-radius:.45rem}}section span{{background:#183246;padding:.7rem 1rem;border-radius:.5rem}}table{{width:100%;border-collapse:collapse;background:#132335}}th,td{{padding:.75rem;text-align:left;border-bottom:1px solid #294257}}th{{color:#a6c6de}}.table{{overflow:auto}}
</style></head><body><main><small>ERP PROVA · POSTGRESQL · SALT OKUNUR</small><h1>Haftalık satış siparişleri</h1><p><b>{week:%d.%m.%Y} – {week+timedelta(days=6):%d.%m.%Y}</b> · Sipariş tarihine göre yalnızca onaylı siparişler; taslak ve iptal hariç. Bu tutarlar fatura veya tahsilat değildir.</p><nav aria-label="Hafta değiştir"><a href="/?week={before}">Önceki hafta</a><a href="/?week={after}">Sonraki hafta</a></nav><form method="get"><label for="week">Haftanın pazartesi günü</label><input type="date" id="week" name="week" value="{week}" required><button>Raporu getir</button></form><section aria-label="Para birimine göre toplam">{totals}</section><div class="table"><table><thead><tr>{headings}</tr></thead><tbody>{entries}</tbody></table></div><p>Tutarlar satır bazında yuvarlanır ve para birimi bazında ayrı toplanır. Sayfayı yenileyince rapor tekrar sorgulanır.</p></main></body></html>"""
class Handler(BaseHTTPRequestHandler):
    def setup(self):
        self.request.settimeout(5)
        super().setup()
    def do_GET(self):
        if self.headers.get('Host') not in (READY,f'localhost:{PORT}'):
            return self.send_error(400)
        url=urlsplit(self.path)
        if url.path!='/':
            return self.send_error(404)
        arg=parse_qs(url.query,keep_blank_values=True).get('week')
        today=datetime.now(ZoneInfo('Europe/Istanbul')).date()
        try:
            if arg and (len(arg)!=1 or not re.fullmatch(r'20[0-9]{2}-[0-9]{2}-[0-9]{2}',arg[0])): raise ValueError()
            week=date.fromisoformat(arg[0]) if arg else today-timedelta(days=today.weekday())
            if week.weekday()!=0 or not 2000<=week.year<=2099: raise ValueError()
        except (TypeError,ValueError):
            return self.send_error(400,WEEK_ERROR)
        try:
            env=dict(os.environ, PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=3000',PGCONNECT_TIMEOUT='2')
            proc=subprocess.run(['psql','-X','-w','-h',LOCAL_PGHOST,'-d',os.environ['PGDATABASE'],'-v','ON_ERROR_STOP=1','-v','week_start='+str(week),'--csv','-q'],input=SQL,text=True,capture_output=True,env=env,timeout=4,check=True)
            data=render(week,list(csv.DictReader(StringIO(proc.stdout)))).encode()
        except (OSError,subprocess.SubprocessError):
            return self.send_error(503,'Demo database unavailable')
        self.send_response(200)
        self.send_header('Content-Type','text/html; charset=utf-8')
        self.send_header('Content-Length',str(len(data)))
        self.send_header('Cache-Control','no-store')
        self.send_header('X-Content-Type-Options','nosniff')
        self.send_header('Content-Security-Policy',"default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'")
        self.end_headers()
        self.wfile.write(data)
    def log_message(self,*args): pass
if __name__=='__main__':
    LOCAL_PGHOST=os.environ.get('PGHOST','127.0.0.1')
    if not os.environ.get('PGDATABASE') or os.environ.get('PGHOSTADDR') or os.environ.get('PGSERVICE') or not (LOCAL_PGHOST in ('127.0.0.1','::1') or (LOCAL_PGHOST.startswith('/') and ',' not in LOCAL_PGHOST)):
        raise SystemExit('Set PGDATABASE and a local PostgreSQL PGHOST for a disposable test database.')
    if not re.fullmatch(r'[A-Za-z0-9_-]+',os.environ['PGDATABASE']):
        raise SystemExit('PGDATABASE must be a database name, not a connection string.')
    with ThreadingHTTPServer(('127.0.0.1',PORT),Handler) as httpd:
        httpd.timeout=1
        end=time.monotonic()+14400
        while time.monotonic()<end: httpd.handle_request()
