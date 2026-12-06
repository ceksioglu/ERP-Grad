-- Runs every test on an installed database. Nothing is saved.
--   psql -d erp -f database/tests/run-all.sql
\set ON_ERROR_STOP on
\ir core-inventory-tests.sql
\ir hr-tests.sql
\ir sales-tests.sql
\ir manufacturing-tests.sql
\ir purchasing-tests.sql
\ir supplier-invoice-tests.sql
\ir purchasing-seed-chain-tests.sql
\ir full-cycle-test.sql
\ir consistency-checks.sql
