-- Run with psql -v employee_id=7 -f assignment-history.sql using the approved read-only HR database role.
SELECT a.assignment_id, d.department_name AS department, p.position_title AS position,
       supervisor.first_name || ' ' || supervisor.last_name AS supervisor, a.starts_on, a.ends_on
FROM hr.assignment a
JOIN hr.employment j ON j.employment_id = a.employment_id
JOIN core.department d ON d.department_id = a.department_id
JOIN hr.position p ON p.position_id = a.position_id
LEFT JOIN hr.assignment supervisor_assignment ON supervisor_assignment.assignment_id = a.supervisor_assignment_id
LEFT JOIN hr.employment supervisor_employment ON supervisor_employment.employment_id = supervisor_assignment.employment_id
LEFT JOIN core.employee supervisor ON supervisor.employee_id = supervisor_employment.employee_id
WHERE j.employee_id = :'employee_id'::integer
ORDER BY a.starts_on DESC, a.assignment_id DESC;
