-- Cross-module integrity checks for the integrated ERP database.
-- Run after the full build (see full-integration-test.sql). Read-only.

DO $$
DECLARE
    fk RECORD;
    orphan_sql TEXT;
    orphans BIGINT;
    checked INTEGER := 0;
    master TEXT;
BEGIN
    -- 1. Each shared master exists exactly once, in public (no module keeps its own copy).
    FOREACH master IN ARRAY ARRAY['employee', 'item', 'supplier', 'department', 'customer'] LOOP
        IF (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relname = master AND c.relkind = 'r'
              AND n.nspname NOT IN ('pg_catalog', 'information_schema')) <> 1
           OR to_regclass('public.' || master) IS NULL THEN
            RAISE EXCEPTION 'Shared master % must exist once, as public.%', master, master;
        END IF;
    END LOOP;

    -- 2. Every module schema references the shared masters.
    IF EXISTS (
        SELECT s FROM unnest(ARRAY['sales', 'production', 'hr', 'purchasing']) s
        WHERE NOT EXISTS (
            SELECT 1 FROM pg_constraint c
            WHERE c.contype = 'f' AND c.connamespace = s::regnamespace
              AND c.confrelid IN ('public.employee'::regclass, 'public.item'::regclass, 'public.supplier'::regclass,
                                  'public.customer'::regclass, 'public.department'::regclass))
    ) THEN
        RAISE EXCEPTION 'A module schema has no foreign key to the shared masters';
    END IF;

    -- 3. All foreign keys are validated (none added NOT VALID).
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE contype = 'f' AND NOT convalidated
               AND connamespace::regnamespace::text NOT IN ('pg_catalog', 'information_schema')) THEN
        RAISE EXCEPTION 'Found a NOT VALID foreign key';
    END IF;

    -- 4. No orphan rows behind any foreign key (also catches disabled triggers / bulk loads).
    FOR fk IN
        SELECT c.conname, c.conrelid::regclass AS child, c.confrelid::regclass AS parent,
               array_agg(ca.attname ORDER BY k.ord) AS child_cols,
               array_agg(pa.attname ORDER BY k.ord) AS parent_cols
        FROM pg_constraint c
        CROSS JOIN LATERAL unnest(c.conkey, c.confkey) WITH ORDINALITY AS k(ck, pk, ord)
        JOIN pg_attribute ca ON ca.attrelid = c.conrelid AND ca.attnum = k.ck
        JOIN pg_attribute pa ON pa.attrelid = c.confrelid AND pa.attnum = k.pk
        WHERE c.contype = 'f'
          AND c.connamespace::regnamespace::text NOT IN ('pg_catalog', 'information_schema')
        GROUP BY c.oid, c.conname, c.conrelid, c.confrelid
    LOOP
        SELECT format('SELECT count(*) FROM %s c WHERE %s AND NOT EXISTS (SELECT 1 FROM %s p WHERE %s)',
                      fk.child,
                      string_agg(format('c.%I IS NOT NULL', cc), ' AND '),
                      fk.parent,
                      string_agg(format('p.%I = c.%I', pc, cc), ' AND '))
          INTO orphan_sql
          FROM unnest(fk.child_cols, fk.parent_cols) AS u(cc, pc);
        EXECUTE orphan_sql INTO orphans;
        IF orphans > 0 THEN
            RAISE EXCEPTION '% orphan row(s) in % (%)', orphans, fk.child, fk.conname;
        END IF;
        checked := checked + 1;
    END LOOP;

    RAISE NOTICE 'PASS: % foreign keys checked across all modules, no orphan rows', checked;
END $$;

\echo 'Foreign keys from each module to the shared master tables:'
SELECT c.connamespace::regnamespace AS module_schema,
       c.confrelid::regclass        AS shared_master,
       count(*)                     AS foreign_keys
FROM pg_constraint c
WHERE c.contype = 'f'
  AND c.confrelid IN ('public.employee'::regclass, 'public.item'::regclass, 'public.supplier'::regclass,
                      'public.customer'::regclass, 'public.department'::regclass)
  AND c.connamespace <> 'public'::regnamespace
GROUP BY 1, 2
ORDER BY c.connamespace::regnamespace::text, c.confrelid::regclass::text;
