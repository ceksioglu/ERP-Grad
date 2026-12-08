using System;
using System.Collections.Generic;

namespace Erp.Core.Data;

public partial class Supplier
{
    public int SupplierId { get; set; }

    public string SupplierCode { get; set; } = null!;

    public string SupplierName { get; set; } = null!;

    public string? TaxOffice { get; set; }

    public string? TaxNumber { get; set; }

    public string? ContactPerson { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Address { get; set; }

    public string? City { get; set; }

    public int? PaymentTermsDays { get; set; }

    public bool IsActive { get; set; }
}
