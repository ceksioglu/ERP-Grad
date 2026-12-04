-- Shared by the test files.

-- Runs a statement that must fail on the named constraint.
CREATE FUNCTION pg_temp.must_fail(expected_constraint TEXT, statement TEXT) RETURNS void LANGUAGE plpgsql AS $$
DECLARE
    actual TEXT;
BEGIN
    BEGIN
        EXECUTE statement;
    EXCEPTION WHEN integrity_constraint_violation THEN
        GET STACKED DIAGNOSTICS actual = CONSTRAINT_NAME;
        IF actual = expected_constraint THEN
            RETURN;
        END IF;
        RAISE EXCEPTION 'Expected %, got %: %', expected_constraint, actual, statement;
    END;
    RAISE EXCEPTION 'Accepted, but should fail on %: %', expected_constraint, statement;
END;
$$;
