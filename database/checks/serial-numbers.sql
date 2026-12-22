-- Serial-numbered items to put right around migrations 0008 and 0009. It only reads. Run it before upgrading a
-- database that already has data, and again afterwards:
--   psql -d erp -f database/checks/serial-numbers.sql
-- What to do about each problem is in database/migrations/README.md.
BEGIN READ ONLY;

\echo '1. Serial-numbered and purchasable: migration 0008 stops on these.'
SELECT item_id, item_code, item_name
FROM core.item
WHERE is_serialized AND is_purchasable
ORDER BY item_code;

\echo '2. Serial-numbered materials in BOMs that are in use: they can no longer be issued to production (INV-9).'
SELECT i.item_code AS material, p.item_code AS used_in, b.revision, b.status
FROM engineering.bom_line l
JOIN core.item i ON i.item_id = l.component_item_id AND i.is_serialized
JOIN engineering.bom b USING (bom_id)
JOIN core.item p ON p.item_id = b.item_id
WHERE b.status <> 'OBSOLETE'
ORDER BY 1, 2, 3;

\echo '3. Stock and serial numbers that disagree. More stock than units: some have no serial number. More units than stock: some left without being marked.'
SELECT i.item_code, s.stock, s.units
FROM core.item i
CROSS JOIN LATERAL (
    SELECT (SELECT COALESCE(SUM(quantity_on_hand), 0) FROM inventory.stock_balance WHERE item_id = i.item_id) AS stock,
           (SELECT COUNT(*) FROM production.item_unit WHERE item_id = i.item_id AND status = 'IN_STOCK') AS units) s
WHERE i.is_serialized AND s.stock <> s.units
ORDER BY 1;

\echo '4. Units in stock at more than one location: migration 0009 leaves their locations empty.'
SELECT i.item_code, l.location_code, b.quantity_on_hand
FROM core.item i
JOIN inventory.stock_balance b ON b.item_id = i.item_id AND b.quantity_on_hand > 0
JOIN inventory.stock_location l USING (location_id)
WHERE i.is_serialized
  AND (SELECT COUNT(*) FROM inventory.stock_balance o WHERE o.item_id = i.item_id AND o.quantity_on_hand > 0) > 1
ORDER BY 1, 2;

-- Migration 0009 adds the column, so it's read through to_jsonb: this also runs before the upgrade, and then lists the
-- units 0009 won't link.
\echo '5. Units whose production receipt is not known. Before migration 0009: those it leaves empty, because their order does not have exactly one receipt.'
SELECT i.item_code, u.serial_number, u.status, o.order_no, r.receipts
FROM production.item_unit u
JOIN core.item i ON i.item_id = u.item_id
JOIN production.production_order o ON o.production_order_id = u.production_order_id
CROSS JOIN LATERAL (SELECT COUNT(*) AS receipts FROM production.production_receipt p WHERE p.production_order_id = u.production_order_id) r
WHERE to_jsonb(u) ->> 'production_receipt_id' IS NULL
  AND (to_jsonb(u) ? 'production_receipt_id' OR r.receipts <> 1)
ORDER BY 1, 2;

COMMIT;
