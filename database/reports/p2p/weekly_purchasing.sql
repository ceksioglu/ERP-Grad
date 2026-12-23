-- psql -X -v ON_ERROR_STOP=1 -v week_start=2026-12-07 -f weekly_purchasing.sql
-- week_start must be a Monday in YYYY-MM-DD; any other day stops the report with "week_start must be a Monday".
-- The week is [Monday, following Monday).
-- One row per purchase order that had activity in the week: it was ordered, goods were received or returned to
-- the supplier, an invoice or a credit note (or its reversal) was issued, or money moved (payment, refund or
-- reversal). Drafts and cancelled orders are left out.
-- Quantities are in each item's unit. Amounts are in the order's currency: ordered_net excludes tax,
-- invoiced_total and balance_due include it. Cancelled invoices don't count toward invoice totals, balances or
-- the match, but money that moved on them (a payment, refund or reversal) still counts in paid_this_week.
-- Columns ending in _this_week cover the week only. The others show each order as it stands now.
WITH week AS (
    -- A day other than Monday is refused instead of quietly reporting a week that starts midweek.
    SELECT d AS starts_on, d + 7 AS ends_before
    FROM (SELECT CASE WHEN extract(isodow FROM :'week_start'::date) = 1 THEN :'week_start'::date
                      ELSE ('week_start must be a Monday, not ' || to_char(:'week_start'::date, 'FMDay YYYY-MM-DD'))::date END AS d) s
),
-- Ordered quantity and tax-exclusive value per order.
ordered AS (
    SELECT l.order_id, sum(l.quantity) AS ordered_qty, sum(round(l.quantity * l.unit_price, 2)) AS ordered_net
    FROM purchasing.purchase_order_line l
    GROUP BY l.order_id
),
-- Goods: accepted (entered stock), rejected at inspection, returned to the supplier. All time and this week.
received AS (
    SELECT g.order_id,
           sum(l.accepted_quantity) AS accepted_qty,
           sum(l.rejected_quantity) AS rejected_qty,
           sum(l.returned_quantity) AS returned_qty,
           sum(l.accepted_quantity) FILTER (WHERE g.received_on >= w.starts_on AND g.received_on < w.ends_before) AS accepted_this_week
    FROM purchasing.goods_receipt g
    JOIN purchasing.goods_receipt_line l ON l.receipt_id = g.receipt_id
    CROSS JOIN week w
    GROUP BY g.order_id
),
-- Invoices that still count, with what is left to pay: total - credited - paid + refunded.
invoiced AS (
    SELECT i.order_id,
           count(*) AS invoice_count,
           count(*) FILTER (WHERE i.status = 'RECEIVED') AS awaiting_approval,
           count(*) FILTER (WHERE i.status = 'DISPUTED') AS disputed,
           -- An invoice with no lines yet isn't matched (the API says so), so the order can't be MATCHED.
           count(*) FILTER (WHERE NOT EXISTS (SELECT 1 FROM purchasing.supplier_invoice_line il WHERE il.invoice_id = i.invoice_id)) AS without_lines,
           sum(i.total_amount) AS invoiced_total,
           sum(i.total_amount - i.credited_amount - i.paid_amount + i.refunded_amount) AS balance_due
    FROM purchasing.supplier_invoice i
    WHERE i.status <> 'CANCELLED'
    GROUP BY i.order_id
),
-- What each order line is billed for by live invoices, less returns a credit note has settled, and what its receipts kept.
order_line_totals AS (
    SELECT r.order_line_id,
           sum(r.accepted_quantity - r.returned_quantity) AS kept,
           sum(coalesce((SELECT sum(il.quantity) FROM purchasing.supplier_invoice_line il
                         JOIN purchasing.supplier_invoice i ON i.invoice_id = il.invoice_id
                         WHERE il.receipt_line_id = r.receipt_line_id AND i.status <> 'CANCELLED'), 0)
               - coalesce((SELECT sum(pr.quantity) FROM purchasing.purchase_return pr
                           WHERE pr.receipt_line_id = r.receipt_line_id AND pr.credit_note_id IS NOT NULL), 0)) AS billed
    FROM purchasing.goods_receipt_line r
    GROUP BY r.order_line_id
),
-- Returned goods each invoice's credit notes have settled, per receipt line. A reversed note settles none.
settled AS (
    SELECT c.invoice_id, pr.receipt_line_id, sum(pr.quantity) AS quantity, count(*) AS returns
    FROM purchasing.purchase_return pr
    JOIN purchasing.supplier_credit_note c ON c.credit_note_id = pr.credit_note_id
    GROUP BY c.invoice_id, pr.receipt_line_id
),
-- Each invoice line at both prices, with how much of it those returns took: the cheapest with VAT first.
invoice_line AS (
    SELECT t.*, CASE WHEN t.currency_code = 'TRY' THEN least(1.00, t.returned * t.order_price * 0.005) ELSE 0 END AS returned_tolerance
    FROM (
        SELECT il.invoice_line_id, il.invoice_id, il.receipt_line_id, il.quantity, il.unit_price, il.tax_rate, ol.unit_price AS order_price, i.currency_code,
               greatest(least(il.quantity, coalesce(s.quantity, 0) - coalesce(sum(il.quantity) OVER (
                   PARTITION BY il.invoice_id, il.receipt_line_id
                   ORDER BY il.unit_price * (100 + il.tax_rate), il.unit_price, il.invoice_line_id
                   ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0)), 0) AS returned
        FROM purchasing.supplier_invoice_line il
        JOIN purchasing.supplier_invoice i ON i.invoice_id = il.invoice_id
        JOIN purchasing.goods_receipt_line r ON r.receipt_line_id = il.receipt_line_id
        JOIN purchasing.purchase_order_line ol ON ol.order_line_id = r.order_line_id
        LEFT JOIN settled s ON s.invoice_id = il.invoice_id AND s.receipt_line_id = il.receipt_line_id
        WHERE i.status <> 'CANCELLED') t
),
-- What each invoice's credit notes take off its prices, before VAT and in VAT: their amounts, less what the returns they
-- settle were billed for. Returned goods the invoice didn't bill count at the highest price and VAT rate they're known by.
-- Below zero, the returned goods were credited for less than they were billed at; allowed is how far that may go: the
-- tolerance on them, and a cent for each return.
price_credit AS (
    SELECT c.invoice_id,
           sum(c.subtotal_amount) - coalesce(max(own.net), 0) - coalesce(max(other.net), 0) AS net,
           sum(c.tax_amount) - coalesce(max(own.tax), 0) - coalesce(max(other.tax), 0) AS tax,
           coalesce(max(own.allowed_net), 0) + coalesce(max(other.cents), 0) AS allowed_net,
           coalesce(max(own.allowed_tax), 0) + coalesce(max(other.cents), 0) AS allowed_tax
    FROM purchasing.supplier_credit_note c
    LEFT JOIN LATERAL (
        SELECT sum(trunc(l.returned * l.unit_price, 2)) AS net,
               sum(trunc(l.returned * l.unit_price * l.tax_rate / 100, 2)) AS tax,
               sum(l.returned_tolerance) AS allowed_net,
               sum(l.returned_tolerance * l.tax_rate / 100) AS allowed_tax
        FROM invoice_line l WHERE l.invoice_id = c.invoice_id) own ON true
    LEFT JOIN LATERAL (
        SELECT sum(o.net) AS net, sum(trunc(o.net * o.tax_rate / 100, 2)) AS tax, sum(o.returns) * 0.01 AS cents
        FROM (SELECT round((s.quantity - x.on_invoice) * greatest(ol.unit_price, x.highest), 2) AS net, x.tax_rate, s.returns
              FROM settled s
              JOIN purchasing.goods_receipt_line r ON r.receipt_line_id = s.receipt_line_id
              JOIN purchasing.purchase_order_line ol ON ol.order_line_id = r.order_line_id
              CROSS JOIN LATERAL (
                  SELECT coalesce(sum(l.returned) FILTER (WHERE l.invoice_id = s.invoice_id), 0) AS on_invoice,
                         coalesce(max(l.unit_price), 0) AS highest, coalesce(max(l.tax_rate), 20) AS tax_rate
                  FROM invoice_line l WHERE l.receipt_line_id = s.receipt_line_id) x
              WHERE s.invoice_id = c.invoice_id) o) other ON true
    WHERE c.reverses_credit_note_id IS NULL
      AND NOT EXISTS (SELECT 1 FROM purchasing.supplier_credit_note reversal WHERE reversal.reverses_credit_note_id = c.credit_note_id)
    GROUP BY c.invoice_id
),
-- How far each line is from its amount at the order price, and how much more than allowed it bills for goods that stayed.
line_price AS (
    SELECT l.invoice_line_id, l.invoice_id, l.tax_rate, l.unit_price > l.order_price AS above,
           abs(round(l.quantity * l.unit_price, 2) - round(l.quantity * l.order_price, 2))
               <= CASE WHEN l.currency_code = 'TRY' THEN least(1.00, l.quantity * l.order_price * 0.005) ELSE 0 END AS within_tolerance,
           round((l.quantity - l.returned) * l.unit_price, 2) - round((l.quantity - l.returned) * l.order_price, 2)
               - CASE WHEN l.currency_code = 'TRY' THEN least(1.00, (l.quantity - l.returned) * l.order_price * 0.005) ELSE 0 END AS too_much
    FROM invoice_line l
),
-- Whether each invoice's credit notes take off all its lines bill too much with the VAT on it, and credit the returned
-- goods at what they were billed for.
price_cover AS (
    SELECT l.invoice_id,
           coalesce(c.net, 0) >= coalesce(sum(l.too_much) FILTER (WHERE l.too_much > 0), 0)
               AND coalesce(c.tax, 0) >= trunc(coalesce(sum(l.too_much * l.tax_rate / 100) FILTER (WHERE l.too_much > 0), 0), 2) AS prices,
           coalesce(c.net >= -c.allowed_net AND c.tax >= -c.allowed_tax, true) AS returned_goods
    FROM line_price l
    LEFT JOIN price_credit c ON c.invoice_id = l.invoice_id
    GROUP BY l.invoice_id, c.net, c.tax, c.allowed_net, c.allowed_tax
),
-- Three-way match, as GET /api/supplier-invoices/{id}/three-way-match computes it (PUR-12). A line matches when its
-- receipt line and its order line are billed no more than was accepted minus returned (returns settled by a credit note
-- no longer count as billed), and its net amount is within the lower of 1.00 TRY and 0.5% of its amount at the order
-- line's price (the same amount in other currencies), or the invoice's credit notes take off everything its lines billed
-- above that and the VAT on it, and still credit returned goods at what they were billed for. A free line (0 on the order and the invoice) always matches.
match AS (
    SELECT i.order_id,
           bool_and((il.unit_price = 0 AND ol.unit_price = 0)
               OR (r.billed_quantity - coalesce((SELECT sum(pr.quantity) FROM purchasing.purchase_return pr
                                                 WHERE pr.receipt_line_id = r.receipt_line_id AND pr.credit_note_id IS NOT NULL), 0)
                       <= r.accepted_quantity - r.returned_quantity
                   AND t.billed <= t.kept
                   AND (p.within_tolerance OR (p.above AND CASE WHEN p.too_much > 0 THEN v.prices ELSE v.returned_goods END)))) AS all_matched
    FROM purchasing.supplier_invoice i
    JOIN purchasing.supplier_invoice_line il ON il.invoice_id = i.invoice_id
    JOIN line_price p ON p.invoice_line_id = il.invoice_line_id
    JOIN price_cover v ON v.invoice_id = i.invoice_id
    JOIN purchasing.goods_receipt_line r ON r.receipt_line_id = il.receipt_line_id
    JOIN purchasing.purchase_order_line ol ON ol.order_line_id = r.order_line_id
    JOIN order_line_totals t ON t.order_line_id = r.order_line_id
    WHERE i.status <> 'CANCELLED'
    GROUP BY i.order_id
),
-- Money that moved this week for the order's invoices, as signed amounts: a payment counts plus, a refund
-- minus, and a reversal undoes the payment or refund it cancels. Reversals have no allocations of their own.
cash AS (
    SELECT i.order_id, CASE p.payment_type WHEN 'PAYMENT' THEN a.amount ELSE -a.amount END AS amount
    FROM purchasing.supplier_payment p
    JOIN purchasing.supplier_payment_allocation a ON a.payment_id = p.payment_id
    JOIN purchasing.supplier_invoice i ON i.invoice_id = a.invoice_id
    CROSS JOIN week w
    WHERE p.reverses_payment_id IS NULL AND p.paid_on >= w.starts_on AND p.paid_on < w.ends_before
    UNION ALL
    SELECT i.order_id, CASE o.payment_type WHEN 'PAYMENT' THEN -a.amount ELSE a.amount END
    FROM purchasing.supplier_payment r
    JOIN purchasing.supplier_payment o ON o.payment_id = r.reverses_payment_id
    JOIN purchasing.supplier_payment_allocation a ON a.payment_id = o.payment_id
    JOIN purchasing.supplier_invoice i ON i.invoice_id = a.invoice_id
    CROSS JOIN week w
    WHERE r.paid_on >= w.starts_on AND r.paid_on < w.ends_before
),
paid AS (
    SELECT order_id, sum(amount) AS paid_this_week FROM cash GROUP BY order_id
),
active AS (
    SELECT o.order_id
    FROM purchasing.purchase_order o CROSS JOIN week w
    WHERE o.ordered_on >= w.starts_on AND o.ordered_on < w.ends_before
    UNION
    SELECT g.order_id
    FROM purchasing.goods_receipt g CROSS JOIN week w
    WHERE g.received_on >= w.starts_on AND g.received_on < w.ends_before
    UNION
    SELECT i.order_id
    FROM purchasing.supplier_invoice i CROSS JOIN week w
    WHERE i.status <> 'CANCELLED' AND i.issued_on >= w.starts_on AND i.issued_on < w.ends_before
    UNION
    -- Goods sent back to the supplier: the day they left is the date of their PURCHASE_RETURN movement.
    SELECT r.order_id
    FROM purchasing.purchase_return r
    JOIN inventory.stock_movement m ON m.movement_id = r.movement_id
    CROSS JOIN week w
    WHERE m.moved_on >= w.starts_on AND m.moved_on < w.ends_before
    UNION
    -- A credit note, or the note that reverses one.
    SELECT c.order_id
    FROM purchasing.supplier_credit_note c CROSS JOIN week w
    WHERE c.issued_on >= w.starts_on AND c.issued_on < w.ends_before
    UNION
    SELECT order_id FROM cash
),
report AS (
    SELECT o.order_no, s.supplier_code, o.status AS order_status, o.ordered_on, o.currency_code,
           d.ordered_qty, d.ordered_net,
           coalesce(g.accepted_qty, 0)::numeric(12,3) AS accepted_qty,
           coalesce(g.rejected_qty, 0)::numeric(12,3) AS rejected_qty,
           coalesce(g.returned_qty, 0)::numeric(12,3) AS returned_qty,
           coalesce(g.accepted_this_week, 0)::numeric(12,3) AS accepted_this_week,
           coalesce(v.invoice_count, 0) AS invoices,
           CASE WHEN v.invoice_count IS NULL THEN 'NOT INVOICED'
                WHEN m.all_matched IS NULL THEN 'NO LINES YET'
                WHEN NOT m.all_matched THEN 'VARIANCE'
                WHEN v.without_lines > 0 THEN 'INCOMPLETE'
                ELSE 'MATCHED' END AS three_way_match,
           coalesce(v.awaiting_approval, 0) AS awaiting_approval,
           coalesce(v.disputed, 0) AS disputed,
           coalesce(v.invoiced_total, 0)::numeric(22,2) AS invoiced_total,
           coalesce(p.paid_this_week, 0)::numeric(22,2) AS paid_this_week,
           coalesce(v.balance_due, 0)::numeric(22,2) AS balance_due,
           o.order_id
    FROM active a
    JOIN purchasing.purchase_order o ON o.order_id = a.order_id
    JOIN core.supplier s ON s.supplier_id = o.supplier_id
    JOIN ordered d ON d.order_id = o.order_id
    LEFT JOIN received g ON g.order_id = o.order_id
    LEFT JOIN invoiced v ON v.order_id = o.order_id
    LEFT JOIN match m ON m.order_id = o.order_id
    LEFT JOIN paid p ON p.order_id = o.order_id
    WHERE o.status NOT IN ('DRAFT', 'CANCELLED')
)
SELECT order_no, supplier_code, order_status, ordered_on, currency_code,
       ordered_qty, accepted_qty, rejected_qty, returned_qty, accepted_this_week,
       ordered_net, invoices, three_way_match, awaiting_approval, disputed,
       invoiced_total, paid_this_week, balance_due,
       sum(paid_this_week) OVER (PARTITION BY currency_code) AS currency_paid_this_week,
       sum(balance_due) OVER (PARTITION BY currency_code) AS currency_balance_due
FROM report
ORDER BY currency_code, ordered_on, order_id;
