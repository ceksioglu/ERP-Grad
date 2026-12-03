-- Apply after o2c-database.sql.
BEGIN;
CREATE FUNCTION sales.require_active_order_creator() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE active boolean;
BEGIN
    SELECT is_active INTO active FROM public.employee
    WHERE employee_id = NEW.created_by FOR SHARE;
    IF active IS DISTINCT FROM true THEN
        RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'New sales orders require an active employee';
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER require_active_order_creator
BEFORE INSERT ON sales.sales_order
FOR EACH ROW EXECUTE FUNCTION sales.require_active_order_creator();

COMMIT;
