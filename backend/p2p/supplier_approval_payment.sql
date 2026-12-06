-- PUR-13/14/15/19. Records ERP transactions; never calls a bank.
CREATE FUNCTION purchasing.approve_supplier_invoice(p_invoice_id integer, p_actor integer,
    p_acknowledge_price_difference boolean DEFAULT false)
RETURNS text LANGUAGE plpgsql AS $$
DECLARE i purchasing.supplier_invoice%ROWTYPE; net numeric; vat numeric;
BEGIN
    SELECT * INTO i FROM purchasing.supplier_invoice WHERE invoice_id=p_invoice_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION USING ERRCODE='P0002', MESSAGE='invoice_not_found'; END IF;
    IF p_actor IS NULL OR NOT EXISTS(SELECT 1 FROM core.employee WHERE employee_id=p_actor) THEN
        RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='invalid_approver';
    END IF;
    IF i.status='APPROVED' THEN RETURN 'already_approved'; END IF;
    IF i.status<>'RECEIVED' THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='invoice_cannot_be_approved';
    END IF;
    SELECT sum(round(l.quantity*l.unit_price,2)),
           sum(round(round(l.quantity*l.unit_price,2)*l.tax_rate/100,2))
    INTO net,vat FROM purchasing.supplier_invoice_line l WHERE l.invoice_id=p_invoice_id;
    IF net IS NULL OR (i.subtotal_amount,i.tax_amount) IS DISTINCT FROM (net,vat) THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='invoice_totals_do_not_match';
    END IF;
    IF p_acknowledge_price_difference IS DISTINCT FROM true AND EXISTS (
        SELECT 1 FROM purchasing.v_three_way_match_audit a
        WHERE a.invoice_id=p_invoice_id AND a.has_price_variance
    ) THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='price_difference_needs_review';
    END IF;
    UPDATE purchasing.supplier_invoice SET status='APPROVED',approved_by=p_actor WHERE invoice_id=p_invoice_id;
    RETURN 'approved';
END;
$$;

CREATE FUNCTION purchasing.record_supplier_payment(p_invoice_id integer, p_request uuid,
    p_amount numeric, p_paid_on date, p_actor integer)
RETURNS TABLE(result text,payment_no text,balance_due numeric)
LANGUAGE plpgsql AS $$
DECLARE i purchasing.supplier_invoice%ROWTYPE; previous purchasing.supplier_payment%ROWTYPE;
        new_payment_id integer; reference text; due numeric;
BEGIN
    IF p_request IS NULL OR p_paid_on IS NULL OR p_actor IS NULL OR p_amount IS NULL
       OR NOT (p_amount BETWEEN 0.01 AND 99999999999999999999.99)
       OR p_amount<>round(p_amount,2) THEN
        RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='invalid_payment';
    END IF;
    SELECT * INTO i FROM purchasing.supplier_invoice WHERE invoice_id=p_invoice_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION USING ERRCODE='P0002', MESSAGE='invoice_not_found'; END IF;
    reference=replace(p_request::text,'-','');
    due=i.total_amount-i.credited_amount-i.paid_amount+i.refunded_amount;
    SELECT * INTO previous FROM purchasing.supplier_payment p WHERE p.payment_no=reference;
    IF FOUND THEN
        IF previous.payment_type='PAYMENT' AND previous.paid_on=p_paid_on AND previous.amount=p_amount
           AND previous.recorded_by=p_actor AND EXISTS (
               SELECT 1 FROM purchasing.supplier_payment_allocation a
               WHERE a.payment_id=previous.payment_id AND a.invoice_id=p_invoice_id AND a.amount=p_amount
           ) THEN
            RETURN QUERY SELECT 'already_paid'::text,reference,due;
            RETURN;
        END IF;
        RAISE EXCEPTION USING ERRCODE='23505', MESSAGE='payment_request_conflict';
    END IF;
    IF i.status<>'APPROVED' OR i.approved_by IS NULL THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='invoice_not_approved';
    END IF;
    IF p_paid_on<i.issued_on THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='payment_before_invoice';
    END IF;
    IF p_amount>due THEN
        RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='payment_exceeds_balance';
    END IF;
    INSERT INTO purchasing.supplier_payment
      (payment_no,supplier_id,paid_on,payment_method,currency_code,amount,allocated_amount,recorded_by)
    VALUES (reference,i.supplier_id,p_paid_on,'BANK_TRANSFER',i.currency_code,p_amount,p_amount,p_actor)
    RETURNING payment_id INTO new_payment_id;
    INSERT INTO purchasing.supplier_payment_allocation(payment_id,invoice_id,supplier_id,currency_code,amount)
    VALUES (new_payment_id,p_invoice_id,i.supplier_id,i.currency_code,p_amount);
    UPDATE purchasing.supplier_invoice SET paid_amount=paid_amount+p_amount WHERE invoice_id=p_invoice_id;
    RETURN QUERY SELECT 'paid'::text,reference,due-p_amount;
END;
$$;
