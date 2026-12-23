using Erp.Core.Resources;
using Erp.Shared.Errors;
using Microsoft.AspNetCore.Http;

namespace Erp.Core.Errors;

/// <summary>Errors of the Core module. Their texts are in Resources/Messages.resx and Messages.tr.resx, keyed by code.</summary>
public static class CoreErrors
{
    private static ErpError Error(string code, int status) => new(code, status, typeof(Messages));

    public static readonly ErpError CustomerCodeTaken = Error("customer_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError CustomerTaxNumberTaken = Error("customer_tax_number_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidCustomerType = Error("invalid_customer_type", StatusCodes.Status400BadRequest);
    public static readonly ErpError SupplierCodeTaken = Error("supplier_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError SupplierTaxNumberTaken = Error("supplier_tax_number_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError NegativePaymentTerms = Error("negative_payment_terms", StatusCodes.Status400BadRequest);
    public static readonly ErpError DepartmentCodeTaken = Error("department_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError DepartmentNameTaken = Error("department_name_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError DepartmentOwnParent = Error("department_own_parent", StatusCodes.Status400BadRequest);
    public static readonly ErpError ParentDepartmentNotFound = Error("parent_department_not_found", StatusCodes.Status400BadRequest);
    public static readonly ErpError EmployeeNoTaken = Error("employee_no_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError EmployeeDetailsChanged = Error("employee_details_changed", StatusCodes.Status409Conflict);
    public static readonly ErpError EmployeeEmailTaken = Error("employee_email_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemCodeTaken = Error("item_code_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError ItemNeedsRole = Error("item_needs_role", StatusCodes.Status400BadRequest);
    public static readonly ErpError SellableItemNeedsPrice = Error("sellable_item_needs_price", StatusCodes.Status400BadRequest);

    /// <summary>CORE-11: a serial-numbered item is made, not bought.</summary>
    public static readonly ErpError SerializedItemNotPurchasable = Error("serialized_item_not_purchasable", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidListPrice = Error("invalid_list_price", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidStandardCost = Error("invalid_standard_cost", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidReorderLevel = Error("invalid_reorder_level", StatusCodes.Status400BadRequest);
    public static readonly ErpError NegativeLeadTime = Error("negative_lead_time", StatusCodes.Status400BadRequest);
    public static readonly ErpError UnknownItemCategory = Error("unknown_item_category", StatusCodes.Status400BadRequest);
    public static readonly ErpError UnknownUnit = Error("unknown_unit", StatusCodes.Status400BadRequest);
    public static readonly ErpError InvalidTaxNumber = Error("invalid_tax_number", StatusCodes.Status400BadRequest);
    public static readonly ErpError CustomerNotFound = Error("customer_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError SupplierNotFound = Error("supplier_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError DepartmentNotFound = Error("department_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError DepartmentLoop = Error("department_loop", StatusCodes.Status400BadRequest);

    /// <summary>HR-8. Arguments: department code, number of people.</summary>
    public static readonly ErpError DepartmentHasStaff = Error("department_has_staff", StatusCodes.Status409Conflict);

    public static readonly ErpError ItemNotFound = Error("item_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError ItemUnitInUse = Error("item_unit_in_use", StatusCodes.Status409Conflict);

    /// <summary>CORE-11. Argument: item code.</summary>
    public static readonly ErpError ItemSerializedInUse = Error("item_serialized_in_use", StatusCodes.Status409Conflict);
    public static readonly ErpError EmployeeNotFound = Error("employee_not_found", StatusCodes.Status404NotFound);

    /// <summary>CORE-7 (P-9): a closed-period date of today or later. Argument: the date.</summary>
    public static readonly ErpError ClosedPeriodNotPast = Error("closed_period_not_past", StatusCodes.Status400BadRequest);

    /// <summary>CORE-7 (P-9): a closed-period date before the one in force. Arguments: the date, the one in force.</summary>
    public static readonly ErpError ClosedPeriodBackwards = Error("closed_period_backwards", StatusCodes.Status409Conflict);

    // Accounts and sign-in
    public static readonly ErpError InvalidCredentials = Error("invalid_credentials", StatusCodes.Status401Unauthorized);
    public static readonly ErpError AccountLocked = Error("account_locked", StatusCodes.Status403Forbidden);
    public static readonly ErpError PasswordTooWeak = Error("password_too_weak", StatusCodes.Status400BadRequest);
    public static readonly ErpError CurrentPasswordWrong = Error("current_password_wrong", StatusCodes.Status400BadRequest);
    public static readonly ErpError UsernameTaken = Error("username_taken", StatusCodes.Status409Conflict);
    public static readonly ErpError InvalidUsername = Error("invalid_username", StatusCodes.Status400BadRequest);
    public static readonly ErpError EmployeeHasAccount = Error("employee_has_account", StatusCodes.Status409Conflict);
    public static readonly ErpError UnknownEmployee = Error("unknown_employee", StatusCodes.Status400BadRequest);
    public static readonly ErpError UnknownRole = Error("unknown_role", StatusCodes.Status400BadRequest);
    public static readonly ErpError UserNotFound = Error("user_not_found", StatusCodes.Status404NotFound);
    public static readonly ErpError CannotLockOwnAccount = Error("cannot_lock_own_account", StatusCodes.Status409Conflict);
    public static readonly ErpError CannotRemoveOwnAdminRole = Error("cannot_remove_own_admin_role", StatusCodes.Status409Conflict);
    public static readonly ErpError LastAdmin = Error("last_admin", StatusCodes.Status409Conflict);

    /// <summary>The error each core and auth constraint turns into (backend-rules.md rule 6).</summary>
    public static readonly ConstraintErrors Constraints = new(
        new Dictionary<string, ErpError>
        {
            ["core.customer_customer_code_key"] = CustomerCodeTaken,
            ["core.customer_tax_number_key"] = CustomerTaxNumberTaken,
            ["core.customer_customer_type_check"] = InvalidCustomerType,
            ["core.supplier_supplier_code_key"] = SupplierCodeTaken,
            ["core.supplier_tax_number_key"] = SupplierTaxNumberTaken,
            ["core.supplier_payment_terms_days_check"] = NegativePaymentTerms,
            ["core.department_department_code_key"] = DepartmentCodeTaken,
            ["core.department_department_name_key"] = DepartmentNameTaken,
            ["core.department_not_own_parent"] = DepartmentOwnParent,
            ["core.department_parent_department_id_fkey"] = ParentDepartmentNotFound,
            ["core.employee_employee_no_key"] = EmployeeNoTaken,
            ["core.employee_email_key"] = EmployeeEmailTaken,
            ["core.item_item_code_key"] = ItemCodeTaken,
            ["core.item_has_role"] = ItemNeedsRole,
            ["core.sellable_has_price"] = SellableItemNeedsPrice,
            ["core.serialized_not_purchasable"] = SerializedItemNotPurchasable,
            ["core.item_list_price_check"] = InvalidListPrice,
            ["core.item_standard_cost_check"] = InvalidStandardCost,
            ["core.item_reorder_level_check"] = InvalidReorderLevel,
            ["core.item_lead_time_days_check"] = NegativeLeadTime,
            ["core.item_category_code_fkey"] = UnknownItemCategory,
            ["core.item_unit_code_fkey"] = UnknownUnit,
            ["auth.user_normalized_user_name_key"] = UsernameTaken,
            ["auth.user_employee_id_key"] = EmployeeHasAccount,
            ["auth.user_employee_id_fkey"] = UnknownEmployee,
        },
        Unmapped:
        [
            "auth.role_normalized_name_key", // roles are fixed; only SQL scripts add them
            "core.closed_period_closed_through_key", // the closed-period date only moves forward, under a lock
        ]);
}
