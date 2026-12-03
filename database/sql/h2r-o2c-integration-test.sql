-- Requires db_init, o2c-database, h2r-prototype, and h2r-o2c-policy.
BEGIN;
DO $$
DECLARE staff integer; dep integer; cust integer; so integer; new_order integer;
BEGIN
  SELECT department_id INTO STRICT dep FROM public.department WHERE department_code='SAT';
  SELECT min(customer_id) INTO cust FROM public.customer;
  INSERT INTO public.employee(employee_no,first_name,last_name,job_title,hire_date)
    VALUES ('H2R-O2C01','Demo','Employee','Sales Associate',CURRENT_DATE-5)
    RETURNING employee_id INTO staff;
  PERFORM hr.assign_employee(staff,dep,'Sales Associate',CURRENT_DATE-5);
  INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
    VALUES ('SO-H2R-TEST',cust,CURRENT_DATE-2,'TRY',staff) RETURNING order_id INTO so;
  PERFORM hr.separate_employee(staff,CURRENT_DATE-1,'RESIGNED');
  IF NOT EXISTS (SELECT 1 FROM sales.sales_order WHERE order_id=so AND created_by=staff)
     OR EXISTS (SELECT 1 FROM hr.current_employee_assignment WHERE employee_id=staff)
     OR NOT EXISTS(SELECT 1 FROM public.employee WHERE employee_id=staff AND NOT is_active) THEN
    RAISE EXCEPTION 'Historical O2C reference or H2R separation invalid';
  END IF;
  RAISE NOTICE 'PASS: separation preserved historical sales order and hid current assignment';
  BEGIN
    INSERT INTO sales.sales_order(order_no,customer_id,ordered_on,currency_code,created_by)
      VALUES ('SO-H2R-NEW',cust,CURRENT_DATE,'TRY',staff) RETURNING order_id INTO new_order;
  EXCEPTION WHEN check_violation THEN
    IF SQLERRM <> 'New sales orders require an active employee' THEN RAISE; END IF;
    RAISE NOTICE 'New sale by inactive employee was rejected';
  END;
  IF new_order IS NOT NULL THEN
    RAISE EXCEPTION 'New order by inactive employee was accepted';
  END IF;
END; $$;
ROLLBACK;
