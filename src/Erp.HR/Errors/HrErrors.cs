using Erp.HR.Resources;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.HR.Errors;

internal static class HrErrors
{
    internal static readonly ErpError EmployeeNotFound = new("hr_employee_not_found", StatusCodes.Status404NotFound, typeof(Messages));
    internal static readonly ErpError EmployeeDate = new("hr_assignment_employee_date", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError InvalidSelection = new("hr_assignment_inactive_selection", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError DateOrder = new("hr_assignment_date_order", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError SupervisorDate = new("hr_assignment_supervisor_date", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError SupervisorPeriodInUse = new("hr_assignment_supervisor_period_in_use", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError SupervisorCycle = new("hr_assignment_supervisor_cycle", StatusCodes.Status409Conflict, typeof(Messages));

    internal static readonly ErpError HireDate = new("hr_employment_hire_date", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError NotSeparated = new("hr_employment_not_separated", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError RehireDate = new("hr_employment_rehire_date", StatusCodes.Status409Conflict, typeof(Messages));

    internal static readonly ErpError InvalidEmploymentTransition = new("hr_employment_invalid_transition", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError StaleEmploymentStatus = new("employment_status_stale", StatusCodes.Status409Conflict, typeof(Messages));

    internal static readonly ErpError SeparationToday = new("hr_employment_separation_today", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError InvalidSeparationReason = new("hr_employment_separation_reason", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError InvalidSeparationState = new("hr_employment_separation_state", StatusCodes.Status409Conflict, typeof(Messages));
    internal static readonly ErpError SeparationOpenProduction = new("hr_employment_open_production", StatusCodes.Status409Conflict, typeof(Messages));

    internal static readonly ConstraintErrors Constraints = new(new Dictionary<string, ErpError>
    {
        ["hr.assignment_no_overlap"] = DateOrder,
        ["hr.employment_no_overlap"] = RehireDate,
    });
}
