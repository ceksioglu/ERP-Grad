-- Installs the whole database, with sample data. Run with psql on an empty database:
--   createdb erp
--   psql -d erp -f database/install.sql
-- Add -v schema_only=1 to leave out the sample data.
-- It runs as one transaction, so a failed install leaves nothing behind.
\set ON_ERROR_STOP on
SET client_encoding = 'UTF8';

BEGIN;
\ir schema/01-core.sql
\ir schema/02-inventory.sql
\ir schema/03-hr.sql
\ir schema/04-sales.sql
\ir schema/05-manufacturing.sql
\ir schema/06-purchasing.sql
\ir schema/07-api.sql
\ir schema/08-auth.sql
-- Later changes, one numbered file each in database/migrations, go here in order.
\ir migrations/0001-stock-location-active.sql
\ir migrations/0002-valid-sample-tax-numbers.sql
\ir migrations/0003-hr-employment-status-events.sql
\ir migrations/0004-closed-period.sql
\ir migrations/0005-sales-shipment-document.sql
\ir migrations/0006-purchasing-credit-note-numbers-per-supplier.sql
\ir migrations/0007-plan-stock-claimed.sql
\ir migrations/0008-serialized-not-purchasable.sql
\ir migrations/0009-item-unit-location.sql
\ir migrations/0010-item-unit-return.sql
\ir migrations/0011-recalculate-planned-totals.sql
\ir migrations/0012-purchasing-cancelled-invoice-numbers.sql
\if :{?schema_only}
\else
\ir seed/sample-data.sql
\endif
COMMIT;
