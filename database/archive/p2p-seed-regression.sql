-- Run on a fresh database after p2p_schema.sql.
DO $$
DECLARE rel text; cnt integer;
BEGIN
    FOREACH rel IN ARRAY ARRAY['purchase_requisition','purchase_order','goods_receipt','supplier_invoice','supplier_payment'] LOOP
        EXECUTE format('SELECT count(*) FROM purchasing.%I',rel) INTO cnt;
        IF cnt <> 5 THEN RAISE EXCEPTION 'Expected 5 P2P seed headers in %, got %',rel,cnt; END IF;
    END LOOP;
    FOREACH rel IN ARRAY ARRAY['purchase_requisition_line','purchase_order_line','goods_receipt_line','supplier_invoice_line','three_way_match'] LOOP
        EXECUTE format('SELECT count(*) FROM purchasing.%I',rel) INTO cnt;
        IF cnt <> 6 THEN RAISE EXCEPTION 'Expected 6 P2P seed lines in %, got %',rel,cnt; END IF;
    END LOOP;
    IF 2 <> (
        SELECT count(*) FROM purchasing.supplier_invoice i
        JOIN purchasing.supplier_invoice_line il USING (invoice_id)
        JOIN purchasing.goods_receipt_line gl USING (receipt_line_id)
        JOIN purchasing.purchase_order_line pl ON pl.order_line_id=gl.order_line_id
        JOIN purchasing.purchase_requisition_line rl ON rl.requisition_line_id=pl.requisition_line_id
        WHERE i.invoice_no='FAT-EGE-2026-0401' AND il.line_no=gl.line_no
          AND gl.line_no=pl.line_no AND pl.line_no=rl.line_no
          AND il.order_line_id=pl.order_line_id
          AND il.item_id=gl.item_id AND gl.item_id=pl.item_id AND pl.item_id=rl.item_id
      ) THEN RAISE EXCEPTION 'Screws and varnish did not maintain distinct PR→PO→GR→invoice links'; END IF;
    IF NOT EXISTS (
        SELECT 1 FROM purchasing.supplier_invoice i
        JOIN purchasing.supplier_payment_allocation a USING (invoice_id)
        WHERE i.invoice_no='FAT-DGU-2026-0301' AND i.status='PARTIALLY_PAID'
        GROUP BY i.invoice_id,i.total_amount
        HAVING i.total_amount - sum(a.allocated_amount) = 5800
    ) THEN RAISE EXCEPTION 'Wrong balance on the partially paid example invoice'; END IF;
    RAISE NOTICE 'PASS: P2P multi-line sample loads and retains each source row';
END $$;
