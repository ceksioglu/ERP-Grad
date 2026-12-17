-- PostgreSQL report. Run with psql -v employee_id=7 -f employment-status-timeline.sql.
-- Use the approved HR database role. It produces only a selected employee's status changes.
SELECT event.occurred_at AT TIME ZONE 'UTC' AS recorded_at_utc,
       employment.employment_id AS employment_period,
       event.previous_status,
       event.new_status,
       actor.employee_no AS recorded_by_employee_no
FROM hr.employment_status_event AS event
JOIN hr.employment AS employment USING (employment_id)
JOIN core.employee AS actor ON actor.employee_id = event.actor_employee_id
WHERE employment.employee_id = :'employee_id'::integer
ORDER BY event.occurred_at DESC, event.status_event_id DESC;
