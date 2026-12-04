-- ============================================================================
-- MISY4901 Retail ERP: full integration test (all cycles on one clean database)
-- ----------------------------------------------------------------------------
-- Builds the whole ERP in dependency order, runs every module test, then checks
-- that the cross-module foreign keys (O2C, P2M, H2R, P2P -> shared masters) are
-- valid and that no row anywhere points to a missing parent.
--
-- Run with psql (or pgAdmin > Tools > PSQL Tool) on an EMPTY database, from any folder:
--     createdb erp_test
--     psql -d erp_test -f database/sql/full-integration-test.sql
-- The first error stops the run. The last lines must read "INTEGRATION TEST PASSED".
-- ============================================================================
\set ON_ERROR_STOP on
\set QUIET on
\pset pager off

\echo '== 1/3 Build: shared masters, O2C, P2M, H2R, P2P, inventory bridge'
\ir db_init.sql
\ir o2c-database.sql
\ir p2m-database.sql
\ir h2r-prototype.sql
\ir h2r-faculty-extension.sql
\ir h2r-o2c-policy.sql
\ir p2p_schema.sql
\ir p2p-inventory-bridge.sql

\echo '== 2/3 Module tests'
\ir h2r-tests.sql
\ir h2r-faculty-tests.sql
\ir h2r-o2c-integration-test.sql
\ir p2p-seed-regression.sql
\ir p2p-integrity-tests.sql
\ir o2c-business-cases.sql
\ir p2m-business-cases.sql
\ir p2p-inventory-integration-tests.sql

\echo '== 3/3 Cross-module checks'
\ir cross-module-integration-tests.sql

\echo 'INTEGRATION TEST PASSED'
