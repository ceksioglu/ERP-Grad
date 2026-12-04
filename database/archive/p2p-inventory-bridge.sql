-- Load after O2C, P2M and P2P. P2P documents and the shared inventory ledger stay distinct.
BEGIN;

ALTER TABLE inventory.inventory_movement
  ADD COLUMN p2p_receipt_line_id integer UNIQUE
    REFERENCES purchasing.goods_receipt_line(receipt_line_id) ON DELETE RESTRICT,
  ADD COLUMN p2p_reversal_of integer UNIQUE
    REFERENCES inventory.inventory_movement(movement_id) ON DELETE RESTRICT,
  ADD COLUMN p2p_reversal_reason text,
  DROP CONSTRAINT inventory_movement_type_check,
  DROP CONSTRAINT inventory_movement_source_check,
  ADD CONSTRAINT inventory_movement_type_check CHECK
    (movement_type IN ('RECEIPT','SALE_ISSUE','PROD_RECEIPT','PROD_ISSUE','P2P_RECEIPT','P2P_REVERSAL')),
  ADD CONSTRAINT inventory_movement_source_check CHECK (
    num_nonnulls(order_line_id,receipt_line_id,material_issue_id,production_receipt_id,
                 p2p_receipt_line_id,p2p_reversal_of)=1 AND
    CASE movement_type
      WHEN 'RECEIPT' THEN receipt_line_id IS NOT NULL
      WHEN 'SALE_ISSUE' THEN order_line_id IS NOT NULL
      WHEN 'PROD_RECEIPT' THEN production_receipt_id IS NOT NULL
      WHEN 'PROD_ISSUE' THEN material_issue_id IS NOT NULL
      WHEN 'P2P_RECEIPT' THEN p2p_receipt_line_id IS NOT NULL
      WHEN 'P2P_REVERSAL' THEN p2p_reversal_of IS NOT NULL
      ELSE false END
  ),
  ADD CONSTRAINT movement_p2p_reversal_reason_check CHECK (
      (movement_type='P2P_REVERSAL' AND p2p_reversal_reason IS NOT NULL AND btrim(p2p_reversal_reason)<>'')
      OR (movement_type<>'P2P_REVERSAL' AND p2p_reversal_reason IS NULL));

CREATE OR REPLACE FUNCTION inventory.signed_quantity(movement_type text, quantity numeric) RETURNS numeric
LANGUAGE sql IMMUTABLE AS $$
  SELECT CASE WHEN movement_type IN ('RECEIPT','PROD_RECEIPT','P2P_RECEIPT') THEN quantity ELSE -quantity END;
$$;

-- Protect posted source documents; holding the parent row lock serializes edits against posting.
CREATE FUNCTION purchasing.freeze_posted_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status='POSTED' THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Posted receipt is immutable; reverse its stock movement instead';
  END IF;
  IF TG_OP='DELETE' THEN RETURN OLD; END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER p2p_freeze_posted_receipt BEFORE UPDATE OR DELETE ON purchasing.goods_receipt
FOR EACH ROW EXECUTE FUNCTION purchasing.freeze_posted_receipt();

CREATE FUNCTION purchasing.guard_receipt_line_edit() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE rid integer; rs text;
BEGIN
  IF TG_OP='UPDATE' AND NEW.receipt_id IS DISTINCT FROM OLD.receipt_id THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Receipt lines cannot be moved between receipts';
  END IF;
  rid := CASE WHEN TG_OP='DELETE' THEN OLD.receipt_id ELSE NEW.receipt_id END;
  SELECT g.status INTO rs FROM purchasing.goods_receipt g WHERE g.receipt_id=rid FOR UPDATE;
  IF rs='POSTED' THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Posted receipt lines are immutable';
  END IF;
  IF TG_OP='DELETE' THEN RETURN OLD; END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER p2p_guard_receipt_line_edit BEFORE INSERT OR UPDATE OR DELETE ON purchasing.goods_receipt_line
FOR EACH ROW EXECUTE FUNCTION purchasing.guard_receipt_line_edit();

CREATE FUNCTION inventory.validate_p2p_movement() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.movement_type='P2P_RECEIPT' AND NOT EXISTS (
    SELECT 1
    FROM purchasing.goods_receipt_line l JOIN purchasing.goods_receipt g USING(receipt_id)
    JOIN purchasing.purchase_order_line pol ON pol.order_line_id=l.order_line_id AND pol.order_id=g.order_id
    JOIN purchasing.purchase_order po ON po.order_id=g.order_id AND po.supplier_id=g.supplier_id
    JOIN public.item i ON i.item_id=l.item_id AND i.is_active AND i.is_purchasable
    WHERE l.receipt_line_id=NEW.p2p_receipt_line_id AND g.status='POSTED'
      AND (g.location_id,l.item_id,g.received_on,l.accepted_quantity,g.received_by)
          = (NEW.location_id,NEW.item_id,NEW.moved_on,NEW.quantity,NEW.recorded_by)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='P2P stock entry must match the accepted quantity of a posted purchase receipt line';
  END IF;
  IF NEW.movement_type='P2P_REVERSAL' AND NOT EXISTS (
    SELECT 1 FROM inventory.inventory_movement origin
    WHERE origin.movement_id=NEW.p2p_reversal_of AND origin.movement_type='P2P_RECEIPT'
      AND (origin.location_id,origin.item_id,origin.quantity)=(NEW.location_id,NEW.item_id,NEW.quantity)
      AND NEW.moved_on BETWEEN origin.moved_on AND CURRENT_DATE
      AND EXISTS(SELECT 1 FROM public.employee e WHERE e.employee_id=NEW.recorded_by AND e.is_active)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='P2P reversal must match its original entry, date and active actor';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER p2p_validate_stock_movement BEFORE INSERT ON inventory.inventory_movement
FOR EACH ROW EXECUTE FUNCTION inventory.validate_p2p_movement();

CREATE FUNCTION purchasing.assert_receipt_stock_complete() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM purchasing.goods_receipt_line l WHERE l.receipt_id=NEW.receipt_id)
     OR EXISTS (
        SELECT 1 FROM purchasing.goods_receipt_line l
        WHERE l.receipt_id=NEW.receipt_id AND l.accepted_quantity>0 AND NOT EXISTS (
          SELECT 1 FROM inventory.inventory_movement m WHERE m.p2p_receipt_line_id=l.receipt_line_id)
     ) THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Use purchasing.post_goods_receipt to publish the receipt and its stock in one transaction';
  END IF;
  RETURN NULL;
END $$;
CREATE CONSTRAINT TRIGGER p2p_receipt_stock_complete
AFTER INSERT OR UPDATE ON purchasing.goods_receipt
DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
WHEN (NEW.status='POSTED')
EXECUTE FUNCTION purchasing.assert_receipt_stock_complete();

-- For a new receipt use INSPECTED. POSTED is allowed for an idempotent retry or
-- explicit backfill of a documented receipt that predates this connection.
CREATE FUNCTION purchasing.post_goods_receipt(p_receipt integer) RETURNS integer LANGUAGE plpgsql AS $$
DECLARE g purchasing.goods_receipt%ROWTYPE; added integer;
BEGIN
  SELECT * INTO STRICT g FROM purchasing.goods_receipt WHERE receipt_id=p_receipt FOR UPDATE;
  IF g.status NOT IN ('INSPECTED','POSTED') THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Receipt must be inspected before posting';
  END IF;
  IF NOT EXISTS (SELECT 1 FROM purchasing.goods_receipt_line l WHERE l.receipt_id=p_receipt) THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Receipt must have lines';
  END IF;
  IF NOT EXISTS (SELECT 1 FROM purchasing.purchase_order po WHERE po.order_id=g.order_id AND po.supplier_id=g.supplier_id)
     OR EXISTS (SELECT 1 FROM purchasing.goods_receipt_line l
          JOIN purchasing.purchase_order_line pl USING(order_line_id)
          WHERE l.receipt_id=p_receipt AND pl.order_id<>g.order_id) THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Receipt supplier and lines must belong to its purchase order';
  END IF;
  IF g.status='INSPECTED' THEN
    UPDATE purchasing.goods_receipt SET status='POSTED' WHERE receipt_id=p_receipt;
  END IF;
  INSERT INTO inventory.inventory_movement
      (movement_no,movement_type,location_id,item_id,moved_on,quantity,recorded_by,p2p_receipt_line_id)
  SELECT 'P2P-GR:'||l.receipt_line_id,'P2P_RECEIPT',g.location_id,l.item_id,
         g.received_on,l.accepted_quantity,g.received_by,l.receipt_line_id
  FROM purchasing.goods_receipt_line l
  WHERE l.receipt_id=p_receipt AND l.accepted_quantity>0
    AND NOT EXISTS(SELECT 1 FROM inventory.inventory_movement m WHERE m.p2p_receipt_line_id=l.receipt_line_id)
  ORDER BY l.line_no
  ON CONFLICT (p2p_receipt_line_id) DO NOTHING;
  GET DIAGNOSTICS added = ROW_COUNT;
  RETURN added;
END $$;

-- Full reversal of a single stock movement; supplier invoicing is unchanged.
CREATE FUNCTION purchasing.reverse_receipt_stock(p_movement integer,p_on date,p_by integer,p_reason text)
RETURNS integer LANGUAGE plpgsql AS $$
DECLARE original inventory.inventory_movement%ROWTYPE; corrected integer;
BEGIN
  SELECT * INTO STRICT original FROM inventory.inventory_movement WHERE movement_id=p_movement FOR UPDATE;
  IF original.movement_type<>'P2P_RECEIPT' THEN
    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Only P2P receipt movements can be reversed here';
  END IF;
  SELECT movement_id INTO corrected FROM inventory.inventory_movement WHERE p2p_reversal_of=p_movement;
  IF FOUND THEN RETURN corrected; END IF;
  INSERT INTO inventory.inventory_movement
    (movement_no,movement_type,location_id,item_id,moved_on,quantity,recorded_by,p2p_reversal_of,p2p_reversal_reason)
  VALUES ('P2P-REV:'||p_movement,'P2P_REVERSAL',original.location_id,original.item_id,p_on,original.quantity,
          p_by,p_movement,p_reason)
  RETURNING movement_id INTO corrected;
  RETURN corrected;
END $$;

COMMIT;
