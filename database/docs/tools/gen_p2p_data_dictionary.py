#!/usr/bin/env python3
"""Generates docs/p2p-data-dictionary.md, the Purchase to Pay reference, from an installed database.

Columns, types, keys, constraints and triggers come from PostgreSQL. Table and column descriptions come from
gen_data_dictionary.py, so the two dictionaries never disagree. Only what is P2P-specific is kept here: the cycle,
the states, which endpoint writes each table, and where each PUR rule is enforced.

It also checks what it writes, and stops with an error when:
- a constraint or trigger named in RULES doesn't exist in the database,
- a status in STATES isn't allowed by the table's check constraint, or an allowed one is missing,
- a purchasing table has no entry in WRITTEN_BY,
- a PUR rule in backend-rules.md has no entry in RULES, or a Backend rule has no test,
- a backend file named in RULES doesn't exist.

Usage, with the usual PGHOST, PGUSER, ... settings:
    PGDATABASE=erp python3 database/docs/tools/gen_p2p_data_dictionary.py
"""
import json
import pathlib
import re
import subprocess
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import gen_data_dictionary as base  # noqa: E402  descriptions and helpers shared with data-dictionary.md

ROOT = pathlib.Path(__file__).resolve().parents[3]
OUT = ROOT / "database" / "docs" / "p2p-data-dictionary.md"
RULES_DOC = ROOT / "database" / "docs" / "backend-rules.md"
TESTS = ROOT / "tests" / "Erp.IntegrationTests" / "Purchasing"
FEATURES = "src/Erp.Purchasing/Features"

# The order tables are listed in: the order documents are created in.
ORDER = [
    "purchasing.item_supplier",
    "purchasing.purchase_requisition", "purchasing.purchase_requisition_line",
    "purchasing.purchase_order", "purchasing.purchase_order_line",
    "purchasing.goods_receipt", "purchasing.goods_receipt_line",
    "purchasing.supplier_invoice", "purchasing.supplier_invoice_line",
    "purchasing.supplier_credit_note", "purchasing.purchase_return",
    "purchasing.supplier_payment", "purchasing.supplier_payment_allocation",
]

# Which API calls write each table. Running totals that other documents change are listed too.
WRITTEN_BY = {
    "purchasing.item_supplier": [
        "No endpoint yet: sample data only. Orders read it for the default price (`unit_price`).",
    ],
    "purchasing.purchase_requisition": [
        "`POST /api/purchase-requisitions` creates a `DRAFT`",
        "`POST /api/purchase-requisitions/{id}/submit`, `/approve`, `/reject`, `/cancel` change `status`",
        "`POST /api/production-plans/{id}/close` cancels the plan's requisition while it isn't approved",
        "`IRequisitionService` (used by Manufacturing, MFG-23) creates a `SUBMITTED` one with `production_plan_id`",
        "Ordering its last line sets `CLOSED`; a line coming off its last live order sets `APPROVED` again",
    ],
    "purchasing.purchase_requisition_line": [
        "`POST /api/purchase-requisitions` and `POST /api/purchase-requisitions/{id}/lines` add lines",
        "`DELETE /api/purchase-requisitions/{id}/lines/{lineId}` removes one, while `DRAFT`",
    ],
    "purchasing.purchase_order": [
        "`POST /api/purchase-orders` creates a `DRAFT`",
        "`POST /api/purchase-requisitions/{requisitionId}/purchase-orders` creates one from an approved requisition",
        "`POST /api/purchase-orders/{id}/approve`, `/send`, `/cancel`, `/close` change `status`",
        "A receipt that completes every line sets `CLOSED`. A return with a replacement coming sets it back to `SENT`",
    ],
    "purchasing.purchase_order_line": [
        "`POST /api/purchase-orders/{id}/lines`, `PUT` and `DELETE .../lines/{lineId}`, while `DRAFT`",
        "`received_quantity`: raised by each receipt, lowered by a return with a replacement coming",
    ],
    "purchasing.goods_receipt": ["`POST /api/purchase-orders/{orderId}/receipts`"],
    "purchasing.goods_receipt_line": [
        "`POST /api/purchase-orders/{orderId}/receipts`, with its `RECEIPT` stock movement",
        "`billed_quantity`: raised by invoice lines, lowered when an invoice is cancelled",
        "`returned_quantity`: raised by returns",
    ],
    "purchasing.supplier_invoice": [
        "`POST /api/supplier-invoices` records it as `RECEIVED`",
        "`POST /api/supplier-invoices/{id}/approve` (only when the three-way match passes), `/dispute`, `/resolve`, `/cancel`",
        "`paid_amount`, `refunded_amount`: changed by payments, refunds and their reversals",
        "`credited_amount`: changed by credit notes and their reversals",
    ],
    "purchasing.supplier_invoice_line": [
        "`POST /api/supplier-invoices` and `POST /api/supplier-invoices/{id}/lines`, before approval",
    ],
    "purchasing.supplier_credit_note": [
        "`POST /api/supplier-invoices/{id}/credit-notes`",
        "`POST /api/supplier-invoices/{id}/credit-notes/{creditNoteId}/reverse` adds the reversing row",
    ],
    "purchasing.purchase_return": [
        "`POST /api/goods-receipts/{receiptId}/lines/{lineId}/returns`, with its `PURCHASE_RETURN` stock movement",
        "`credit_note_id`: set when a credit note names the return",
    ],
    "purchasing.supplier_payment": [
        "`POST /api/supplier-payments` (a `PAYMENT` or a `REFUND`)",
        "`POST /api/supplier-payments/{id}/reverse` adds the reversing row",
    ],
    "purchasing.supplier_payment_allocation": ["`POST /api/supplier-payments`, one row per invoice paid"],
}

# Status flows, checked against each table's status check constraint.
STATES = {
    "purchasing.purchase_requisition": [
        ("[*]", "DRAFT", "create"), ("[*]", "SUBMITTED", "IRequisitionService"),
        ("DRAFT", "SUBMITTED", "submit"), ("SUBMITTED", "APPROVED", "approve"),
        ("SUBMITTED", "REJECTED", "reject"), ("DRAFT", "CANCELLED", "cancel"),
        ("SUBMITTED", "CANCELLED", "cancel"), ("APPROVED", "CLOSED", "every line ordered"),
        ("CLOSED", "APPROVED", "a line comes off its last order"),
    ],
    "purchasing.purchase_order": [
        ("[*]", "DRAFT", "create"), ("DRAFT", "APPROVED", "approve"), ("APPROVED", "SENT", "send"),
        ("DRAFT", "CANCELLED", "cancel"), ("APPROVED", "CANCELLED", "cancel, if nothing received"),
        ("SENT", "CANCELLED", "cancel, if nothing received"),
        ("APPROVED", "CLOSED", "close, or fully received"), ("SENT", "CLOSED", "close, or fully received"),
        ("CLOSED", "SENT", "return with replacement"),
    ],
    "purchasing.supplier_invoice": [
        ("[*]", "RECEIVED", "record"), ("RECEIVED", "APPROVED", "approve, match passes"),
        ("RECEIVED", "DISPUTED", "dispute"), ("APPROVED", "DISPUTED", "dispute"),
        ("DISPUTED", "RECEIVED", "resolve, not yet approved"), ("DISPUTED", "APPROVED", "resolve, was approved"),
        ("RECEIVED", "CANCELLED", "cancel"), ("APPROVED", "CANCELLED", "cancel, nothing paid or credited"),
        ("DISPUTED", "CANCELLED", "cancel"),
    ],
}

# Where each PUR rule is enforced: database constraints and triggers by name, and the backend files.
RULES = {
    "PUR-1": ([], ["Common/MasterData.cs (EnsurePurchasableAsync)", "Requisitions/RequisitionHandlers.cs",
                   "Orders/OrderHandlers.cs", "Receipts/ReceiptHandlers.cs"]),
    "PUR-2": (["order_matches_requisition"], ["Orders/OrderHandlers.cs"]),
    "PUR-3": (["approved_requisition_has_approver", "approved_order_has_approver", "approved_invoice_has_approver"],
              ["Requisitions/RequisitionHandlers.cs", "Orders/OrderHandlers.cs", "Invoices/InvoiceHandlers.cs"]),
    "PUR-4": (["receipt_line_matches_receipt", "receipt_line_matches_order", "keep_goods_receipt", "keep_goods_receipt_line"],
              ["Receipts/ReceiptHandlers.cs"]),
    "PUR-5": ([], ["Receipts/ReceiptHandlers.cs"]),
    "PUR-6": (["rejection_has_reason", "receipt_line_not_empty"], ["Receipts/ReceiptHandlers.cs"]),
    "PUR-7": (["received_within_ordered"], ["Receipts/ReceiptHandlers.cs"]),
    "PUR-8": (["accepted_goods_have_movement", "receipt_line_matches_movement", "goods_receipt_line_movement_id_key"],
              ["Receipts/ReceiptHandlers.cs (IStockPosting)"]),
    "PUR-9": (["invoice_matches_order", "supplier_invoice_number_used_once", "supplier_credit_note_supplier_id_credit_note_no_key"],
              ["Invoices/InvoiceHandlers.cs", "Invoices/CreditNoteHandlers.cs"]),
    "PUR-10": ([], ["Invoices/InvoiceHandlers.cs"]),
    "PUR-11": (["invoice_line_matches_receipt", "billed_within_accepted"], ["Invoices/InvoiceHandlers.cs"]),
    "PUR-12": ([], ["Invoices/InvoiceQueries.cs (MatchAsync)", "Invoices/InvoiceHandlers.cs"]),
    "PUR-13": (["paid_invoice_has_approver"], ["Payments/PaymentHandlers.cs"]),
    "PUR-14": (["allocation_matches_payment", "allocation_matches_invoice"], ["Payments/PaymentHandlers.cs"]),
    "PUR-15": (["paid_within_total", "allocated_within_payment"], ["Payments/PaymentHandlers.cs"]),
    "PUR-16": (["keep_supplier_payment", "keep_payment_allocation", "reversal_matches_payment",
                "supplier_payment_reverses_payment_id_key"], ["Payments/PaymentHandlers.cs"]),
    "PUR-17": (["keep_supplier_invoice", "keep_approved_supplier_invoice", "keep_supplier_invoice_line"],
               ["Orders/OrderHandlers.cs", "Invoices/InvoiceHandlers.cs"]),
    "PUR-18": (["returned_within_accepted", "return_matches_receipt", "return_matches_movement"], ["Returns/ReturnHandlers.cs"]),
    "PUR-19": (["credited_within_total", "refunded_within_overpaid"],
               ["Invoices/CreditNoteHandlers.cs", "Payments/PaymentHandlers.cs"]),
}

TRIGGERS = """
SELECT json_agg(json_build_object('table', tgrelid::regclass::text, 'name', tgname, 'definition', pg_get_triggerdef(oid))
                ORDER BY tgname)
FROM pg_trigger WHERE NOT tgisinternal AND tgrelid::regclass::text LIKE 'purchasing.%'
"""


def psql(query):
    result = subprocess.run(["psql", "-X", "-At", "-c", query], capture_output=True, text=True, check=True)
    return json.loads(result.stdout.replace('\\"', '')) or []


def rule_rows():
    """The PUR rows of backend-rules.md: id -> (rule, kind)."""
    rows = {}
    for line in RULES_DOC.read_text(encoding="utf-8").splitlines():
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(cells) == 3 and re.fullmatch(r"PUR-\d+", cells[0]):
            rows[cells[0]] = (cells[1], cells[2])
    return rows


def tests_by_rule():
    """PUR id -> test method names, from [Trait("Rule", ...)] attributes in the Purchasing tests."""
    found = {}
    for path in sorted(TESTS.glob("*.cs")):
        pending = []
        for line in path.read_text(encoding="utf-8").splitlines():
            if m := re.search(r'Trait\("Rule",\s*"(PUR-\d+)"\)', line):
                pending.append(m.group(1))
            elif pending and (m := re.search(r"public async Task (\w+)\(", line)):
                for rule in pending:
                    found.setdefault(rule, []).append(f"{path.stem}.{m.group(1)}")
                pending = []
    return found


def allowed_statuses(table):
    for k in base.keys(table, "c"):
        if "status" in k["columns"] and len(k["columns"]) == 1:
            return set(re.findall(r"'([A-Z_]+)'::character varying", k["rule"]))
    return set()


def main():
    tables = {t["name"]: t for t in psql(base.QUERY)}
    triggers = psql(TRIGGERS)
    rules, tests = rule_rows(), tests_by_rule()
    problems = []

    purchasing = [n for n in tables if n.startswith("purchasing.")]
    problems += [f"Not in ORDER: {n}" for n in purchasing if n not in ORDER]
    problems += [f"No WRITTEN_BY entry: {n}" for n in ORDER if n not in WRITTEN_BY]
    names = {k["name"] for n in purchasing for k in tables[n]["constraints"]} | {t["name"] for t in triggers}
    for rule, (objects, files) in RULES.items():
        problems += [f"{rule}: no constraint or trigger named {o}" for o in objects if o not in names]
        problems += [f"{rule}: no file {FEATURES}/{f.split(' ')[0]}" for f in files if not (ROOT / FEATURES / f.split(" ")[0]).exists()]
    problems += [f"{r} is in backend-rules.md but not in RULES" for r in rules if r not in RULES]
    problems += [f"{r} is a Backend rule with no test" for r, (_, kind) in rules.items() if "Backend" in kind and r not in tests]
    for name, flow in STATES.items():
        used = {s for a, b, _ in flow for s in (a, b)} - {"[*]"}
        allowed = allowed_statuses(tables[name])
        if used != allowed:
            problems.append(f"{name}: states {sorted(used)} differ from the check constraint {sorted(allowed)}")
    if problems:
        raise SystemExit("\n".join(problems))

    by_object = {o: r for r, (objects, _) in RULES.items() for o in objects}
    out = [
        "# P2P Data Dictionary", "",
        "Generated by `tools/gen_p2p_data_dictionary.py` from the installed database. Edit the text there, not here. "
        "Table and column descriptions are shared with [data-dictionary.md](data-dictionary.md).", "",
        "Purchase to Pay (P2P) covers buying goods from suppliers: a department asks for goods, purchasing orders them, "
        "the warehouse receives and inspects them, the supplier's invoice is checked against the order and the receipt, "
        "and the supplier is paid. Everything lives in the `purchasing` schema. "
        "The API that writes it is the `Erp.Purchasing` module ([README](../../src/Erp.Purchasing/README.md)).", "",
        "## Contents", "",
        "1. [The cycle](#the-cycle)",
        "2. [Shared data P2P uses](#shared-data-p2p-uses)",
        "3. [Statuses](#statuses)",
        "4. [Where each rule is enforced](#where-each-rule-is-enforced)",
        "5. [Tables](#tables)",
        "6. [Known gaps](#known-gaps)", "",
        "## The cycle", "",
        "Each step reads the document before it, so a receipt can only exist for an order, an invoice line only for a "
        "receipt line, and a payment only for invoices. The database enforces these links with composite foreign keys.", "",
        "```mermaid",
        "flowchart LR",
        "    PR[Purchase requisition] -->|approved| PO[Purchase order]",
        "    PO -->|approved or sent| GR[Goods receipt]",
        "    GR -->|accepted goods| SM[(inventory.stock_movement RECEIPT)]",
        "    GR --> SI[Supplier invoice]",
        "    SI -->|three-way match: order, receipt, invoice| AP{Approve}",
        "    AP --> PAY[Supplier payment]",
        "    GR -.->|accepted goods sent back| RET[Purchase return]",
        "    RET -.-> SM2[(inventory.stock_movement PURCHASE_RETURN)]",
        "    RET -.-> CN[Supplier credit note]",
        "    CN -.->|lowers balance due| SI",
        "```", "",
        "Dashed steps are corrections. Balance due on an invoice = `total_amount - credited_amount - paid_amount + refunded_amount`.", "",
        "## Shared data P2P uses", "",
        "P2P owns only the `purchasing` schema. It points at these shared tables and never changes them:", "",
        "| Shared table | Used by | Why |", "| --- | --- | --- |",
    ]
    shared = {}
    for name in ORDER:
        for k in base.keys(tables[name], "f"):
            if not k["target"].startswith("purchasing."):
                shared.setdefault(k["target"], []).append(f"`{name.split('.')[1]}.{k['columns'][0]}`")
    why = {
        "core.department": "The department that asks for goods",
        "core.employee": "Who requested, approved, received, inspected or recorded each document",
        "core.item": "What is bought. Checked for `is_active` and `is_purchasable` (PUR-1)",
        "core.supplier": "Who we buy from. New orders need an active supplier (CORE-3)",
        "inventory.stock_location": "Where received goods are stored",
        "inventory.stock_movement": "The stock ledger rows that receipts (`RECEIPT`) and returns (`PURCHASE_RETURN`) post",
        "planning.production_plan": "The production plan whose material shortage a requisition covers (MFG-23)",
    }
    for target in sorted(shared):
        out.append(f"| `{target}` | {', '.join(sorted(set(shared[target])))} | {why.get(target, '')} |")
    out += [
        "",
        "Item flags: P2P checks only `is_purchasable` and `is_active`, when a requisition or order line is added, when it "
        "is submitted or approved, and again at receipt, since the item may have changed in between. The database has no "
        "constraint for this, because a flag on `core.item` can change after a line points at it; the backend checks it "
        "and locks the item row `FOR SHARE` while it does. `is_sellable`, `is_manufacturable` and `is_consumable` don't "
        "matter to P2P: a bought item can be sold as it is (trading goods), used in production (raw material), or both. "
        "Whole-number quantities for items counted in pieces are checked by the shared rule CORE-6.", "",
        "`core.customer` is not used: customers belong to Order to Cash.", "",
        "## Statuses", "",
        "Only the transitions shown are allowed. The backend refuses the others with an error that names the current status.", "",
    ]
    for name, flow in STATES.items():
        out += [f"### `{name}`", "", "```mermaid", "stateDiagram-v2"]
        out += [f"    {a} --> {b} : {label}" for a, b, label in flow]
        out += ["```", ""]
    out += [
        "## Where each rule is enforced", "",
        "The rules are defined in [backend-rules.md](backend-rules.md). A rule held by the database can't be broken "
        "even by SQL typed by hand. Backend files are under `src/Erp.Purchasing/Features`. Every test is in "
        "`tests/Erp.IntegrationTests/Purchasing` and carries `[Trait(\"Rule\", \"PUR-n\")]`. Rules that the database "
        "holds on its own (PUR-4) need no test of their own.", "",
        "| Rule | What it says | Database | Backend | Tests |", "| --- | --- | --- | --- | --- |",
    ]
    for rule in sorted(RULES, key=lambda r: int(r.split("-")[1])):
        objects, files = RULES[rule]
        text = rules.get(rule, ("", ""))[0]
        out.append(f"| {rule} | {text} | {'<br>'.join(f'`{o}`' for o in objects) or '—'} | "
                   f"{'<br>'.join(files)} | {'<br>'.join(f'`{t}`' for t in tests.get(rule, [])) or '—'} |")
    out += ["", "## Tables", ""] + base.diagram([tables[n] for n in ORDER])
    for name in ORDER:
        t = tables[name]
        out += [f"### `{name}`", "", base.TABLES[name], "", "Written by:", ""]
        out += [f"- {w}" for w in WRITTEN_BY[name]]
        out += ["", "| Column | Type | Required | Key | Meaning |", "| --- | --- | --- | --- | --- |"]
        primary = {c for k in base.keys(t, "p") for c in k["columns"]}
        for c in t["columns"]:
            full = f"{name}.{c['name']}"
            meaning = "Generated identifier" if c["identity"] else base.COLUMNS.get(full) or base.COMMON.get(c["name"], "")
            links = sorted({k["target"] for k in base.keys(t, "f") if k["columns"][0] == c["name"]})
            key = ["PK"] * (c["name"] in primary) + [f"FK → `{x}`" for x in links]
            out.append(f"| `{c['name']}` | `{c['type']}` | {'Yes' if c['required'] else ''} | {', '.join(key)} | {meaning} |")
        checks = base.keys(t, "c") + base.keys(t, "u") + base.keys(t, "x") + \
            [k for k in base.keys(t, "f") if len(k["columns"]) > 1]
        if checks:
            out += ["", "| Constraint | Definition | Rule |", "| --- | --- | --- |"]
            out += [f"| `{k['name']}` | `{k['rule'].replace('|', '&#124;')}` | {by_object.get(k['name'], '')} |" for k in checks]
        mine = [g for g in triggers if g["table"] == name]
        if mine:
            out += ["", "| Trigger | Definition | Rule |", "| --- | --- | --- |"]
            out += [f"| `{g['name']}` | `{g['definition'].split(' ', 3)[3]}` | {by_object.get(g['name'], '')} |" for g in mine]
        out.append("")
    out += [
        "## Known gaps", "",
        "- `item_supplier` has no endpoint. Price lists come from the sample data until one is added.",
        "- `is_purchasable` is checked by the backend only (see Shared data). SQL typed by hand could still order an "
        "item that isn't purchasable.",
        "- The \"Where enforced\" column of the PUR rows in `backend-rules.md` was written before the module was built "
        "and still says \"Missing\" for rules enforced now. The table above is the current state.",
    ]
    OUT.write_text("\n".join(out).rstrip() + "\n", encoding="utf-8")
    print(f"{OUT.name}: {len(ORDER)} tables, {len(RULES)} rules, {sum(len(v) for v in tests.values())} rule tests")


if __name__ == "__main__":
    main()
