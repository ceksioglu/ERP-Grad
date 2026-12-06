-- PUR-10/PUR-12: invoice intake and read-only comparison on the shared core.
CREATE FUNCTION purchasing.record_supplier_invoice(
    p_invoice_no text, p_order_id integer, p_supplier_id integer, p_currency text,
    p_issued_on date, p_due_on date, p_recorded_by integer, p_lines jsonb
) RETURNS integer
LANGUAGE plpgsql VOLATILE AS $$
DECLARE
    v_invoice_id integer;
    v_subtotal numeric;
    v_tax numeric;
BEGIN
    IF p_invoice_no IS NULL OR btrim(p_invoice_no) = '' OR length(p_invoice_no) > 50
       OR p_issued_on IS NULL OR p_due_on IS NULL OR p_due_on < p_issued_on
       OR p_recorded_by IS NULL OR p_lines IS NULL OR jsonb_typeof(p_lines) <> 'array' THEN
        RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='invalid_supplier_invoice';
    END IF;
    IF jsonb_array_length(p_lines) NOT BETWEEN 1 AND 1000 THEN
        RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='supplier_invoice_needs_receipt_lines';
    END IF;
    IF EXISTS (
        SELECT 1 FROM jsonb_to_recordset(p_lines)
            AS l(receipt_line_id integer, quantity numeric, unit_price numeric, tax_rate numeric)
        WHERE receipt_line_id IS NULL OR receipt_line_id <= 0
           OR quantity IS NULL OR NOT (quantity BETWEEN 0.001 AND 999999999.999)
           OR quantity <> round(quantity,3)
           OR unit_price IS NULL OR NOT (unit_price BETWEEN 0 AND 9999999999.99)
           OR unit_price <> round(unit_price,2)
           OR tax_rate IS NULL OR NOT (tax_rate BETWEEN 0 AND 100)
           OR tax_rate <> round(tax_rate,2)
    ) THEN
        RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='invalid_supplier_invoice_line';
    END IF;

    PERFORM 1 FROM purchasing.purchase_order o
    WHERE o.order_id=p_order_id AND o.supplier_id=p_supplier_id AND o.currency_code=p_currency
    FOR SHARE OF o;
    IF NOT FOUND THEN
        RAISE EXCEPTION USING ERRCODE='23503', MESSAGE='supplier_invoice_order_mismatch';
    END IF;

    -- Lock shared receipt rows consistently before checking the cumulative billed balance.
    PERFORM r.receipt_line_id
    FROM purchasing.goods_receipt_line r
    JOIN (SELECT DISTINCT receipt_line_id FROM jsonb_to_recordset(p_lines) AS l(receipt_line_id integer)) x
      USING (receipt_line_id)
    WHERE r.order_id=p_order_id
    ORDER BY r.receipt_line_id FOR NO KEY UPDATE OF r;

    IF EXISTS (
        SELECT 1 FROM jsonb_to_recordset(p_lines) AS l(receipt_line_id integer, quantity numeric)
        LEFT JOIN purchasing.goods_receipt_line r
          ON r.receipt_line_id=l.receipt_line_id AND r.order_id=p_order_id
        WHERE r.receipt_line_id IS NULL
    ) THEN
        RAISE EXCEPTION USING ERRCODE='23503', MESSAGE='supplier_invoice_receipt_mismatch';
    END IF;

    -- Once a supplier invoice number has been recorded, even a full-quantity
    -- replay must report "duplicate", not be disguised as an overbilling error.
    IF EXISTS (
        SELECT 1 FROM purchasing.supplier_invoice i
        WHERE i.supplier_id=p_supplier_id AND i.invoice_no=btrim(p_invoice_no)
    ) THEN
        RAISE EXCEPTION USING ERRCODE='23505', MESSAGE='duplicate_supplier_invoice';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM (SELECT receipt_line_id, SUM(quantity) AS billed
              FROM jsonb_to_recordset(p_lines) AS l(receipt_line_id integer, quantity numeric)
              GROUP BY receipt_line_id) x
        JOIN purchasing.goods_receipt_line r USING(receipt_line_id)
        WHERE r.billed_quantity + x.billed > r.accepted_quantity
    ) THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='supplier_invoice_overbilling';
    END IF;

    SELECT SUM(net), SUM(round(net * tax_rate / 100,2))
    INTO v_subtotal, v_tax
    FROM (
        SELECT round(quantity * unit_price,2) AS net, tax_rate
        FROM jsonb_to_recordset(p_lines) AS l(quantity numeric, unit_price numeric, tax_rate numeric)
    ) line_amount;
    INSERT INTO purchasing.supplier_invoice
        (invoice_no,order_id,supplier_id,currency_code,issued_on,due_on,subtotal_amount,tax_amount,recorded_by)
    VALUES (btrim(p_invoice_no),p_order_id,p_supplier_id,p_currency,p_issued_on,p_due_on,v_subtotal,v_tax,p_recorded_by)
    RETURNING invoice_id INTO v_invoice_id;

    INSERT INTO purchasing.supplier_invoice_line
        (invoice_id,line_no,order_id,receipt_line_id,item_id,quantity,unit_price,tax_rate)
    SELECT v_invoice_id,l.ord,p_order_id,r.receipt_line_id,r.item_id,l.quantity,l.unit_price,l.tax_rate
    FROM ROWS FROM (jsonb_to_recordset(p_lines) AS
        (receipt_line_id integer, quantity numeric, unit_price numeric, tax_rate numeric))
        WITH ORDINALITY AS l(receipt_line_id,quantity,unit_price,tax_rate,ord)
    JOIN purchasing.goods_receipt_line r USING(receipt_line_id);

    UPDATE purchasing.goods_receipt_line r SET billed_quantity=r.billed_quantity+x.billed
    FROM (SELECT receipt_line_id,SUM(quantity) AS billed
          FROM jsonb_to_recordset(p_lines) AS l(receipt_line_id integer,quantity numeric)
          GROUP BY receipt_line_id) x
    WHERE r.receipt_line_id=x.receipt_line_id;
    RETURN v_invoice_id;
END;
$$;

-- Grain: one invoice/receipt-line pair. Difference is a signal for review,
-- not a payment decision; a negative quantity variance can be a partial bill.
CREATE VIEW purchasing.v_three_way_match_audit AS
WITH billed AS (
    SELECT invoice_id,receipt_line_id,SUM(quantity) AS billed_quantity,
           MIN(unit_price) AS min_price,MAX(unit_price) AS max_price,
           SUM(round(quantity*unit_price,2)) AS billed_net
    FROM purchasing.supplier_invoice_line
    GROUP BY invoice_id,receipt_line_id
)
SELECT i.invoice_id,i.invoice_no,i.status AS invoice_status,
       o.order_id,o.order_no,ol.order_line_id,g.receipt_id,g.receipt_no,r.receipt_line_id,
       r.item_id,i.currency_code,ol.quantity AS ordered_quantity,r.accepted_quantity,
       b.billed_quantity,b.billed_quantity-r.accepted_quantity AS quantity_variance,
       ol.unit_price AS ordered_unit_price,b.min_price AS min_billed_unit_price,
       b.max_price AS max_billed_unit_price,
       b.min_price-ol.unit_price AS min_unit_price_variance,
       b.max_price-ol.unit_price AS max_unit_price_variance,
       (b.min_price<>ol.unit_price OR b.max_price<>ol.unit_price) AS has_price_variance,
       b.billed_net,
       b.billed_net - round(r.accepted_quantity*ol.unit_price,2) AS amount_variance
FROM billed b
JOIN purchasing.supplier_invoice i USING(invoice_id)
JOIN purchasing.goods_receipt_line r ON r.receipt_line_id=b.receipt_line_id AND r.order_id=i.order_id
JOIN purchasing.goods_receipt g ON g.receipt_id=r.receipt_id AND g.order_id=r.order_id
JOIN purchasing.purchase_order_line ol ON ol.order_line_id=r.order_line_id AND ol.order_id=r.order_id
JOIN purchasing.purchase_order o ON o.order_id=i.order_id;
