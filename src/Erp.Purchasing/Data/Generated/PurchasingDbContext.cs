using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.Purchasing.Data;

public partial class PurchasingDbContext : DbContext
{
    public PurchasingDbContext(DbContextOptions<PurchasingDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Department> Departments { get; set; }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<GoodsReceipt> GoodsReceipts { get; set; }

    public virtual DbSet<GoodsReceiptLine> GoodsReceiptLines { get; set; }

    public virtual DbSet<Item> Items { get; set; }

    public virtual DbSet<ItemSupplier> ItemSuppliers { get; set; }

    public virtual DbSet<PurchaseOrder> PurchaseOrders { get; set; }

    public virtual DbSet<PurchaseOrderLine> PurchaseOrderLines { get; set; }

    public virtual DbSet<PurchaseRequisition> PurchaseRequisitions { get; set; }

    public virtual DbSet<PurchaseRequisitionLine> PurchaseRequisitionLines { get; set; }

    public virtual DbSet<PurchaseReturn> PurchaseReturns { get; set; }

    public virtual DbSet<Supplier> Suppliers { get; set; }

    public virtual DbSet<SupplierCreditNote> SupplierCreditNotes { get; set; }

    public virtual DbSet<SupplierInvoice> SupplierInvoices { get; set; }

    public virtual DbSet<SupplierInvoiceLine> SupplierInvoiceLines { get; set; }

    public virtual DbSet<SupplierPayment> SupplierPayments { get; set; }

    public virtual DbSet<SupplierPaymentAllocation> SupplierPaymentAllocations { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Department>(entity =>
        {
            entity.HasKey(e => e.DepartmentId).HasName("department_pkey");

            entity.ToTable("department", "core");

            entity.HasIndex(e => e.DepartmentCode, "department_department_code_key").IsUnique();

            entity.HasIndex(e => e.DepartmentName, "department_department_name_key").IsUnique();

            entity.HasIndex(e => e.ParentDepartmentId, "ix_department_parent");

            entity.Property(e => e.DepartmentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("department_id");
            entity.Property(e => e.DepartmentCode)
                .HasMaxLength(10)
                .HasColumnName("department_code");
            entity.Property(e => e.DepartmentName)
                .HasMaxLength(100)
                .HasColumnName("department_name");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Location)
                .HasMaxLength(100)
                .HasColumnName("location");
            entity.Property(e => e.ParentDepartmentId).HasColumnName("parent_department_id");

            entity.HasOne(d => d.ParentDepartment).WithMany(p => p.InverseParentDepartment)
                .HasForeignKey(d => d.ParentDepartmentId)
                .HasConstraintName("department_parent_department_id_fkey");
        });

        modelBuilder.Entity<Employee>(entity =>
        {
            entity.HasKey(e => e.EmployeeId).HasName("employee_pkey");

            entity.ToTable("employee", "core");

            entity.HasIndex(e => e.Email, "employee_email_key").IsUnique();

            entity.HasIndex(e => e.EmployeeNo, "employee_employee_no_key").IsUnique();

            entity.Property(e => e.EmployeeId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("employee_id");
            entity.Property(e => e.Email)
                .HasMaxLength(120)
                .HasColumnName("email");
            entity.Property(e => e.EmployeeNo)
                .HasMaxLength(10)
                .HasColumnName("employee_no");
            entity.Property(e => e.FirstName)
                .HasMaxLength(50)
                .HasColumnName("first_name");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.LastName)
                .HasMaxLength(50)
                .HasColumnName("last_name");
            entity.Property(e => e.Phone)
                .HasMaxLength(20)
                .HasColumnName("phone");
        });

        modelBuilder.Entity<GoodsReceipt>(entity =>
        {
            entity.HasKey(e => e.ReceiptId).HasName("goods_receipt_pkey");

            entity.ToTable("goods_receipt", "purchasing");

            entity.HasIndex(e => new { e.ReceiptId, e.OrderId, e.LocationId }, "goods_receipt_receipt_id_order_id_location_id_key").IsUnique();

            entity.HasIndex(e => e.ReceiptNo, "goods_receipt_receipt_no_key").IsUnique();

            entity.HasIndex(e => e.InspectedBy, "ix_goods_receipt_inspector");

            entity.HasIndex(e => e.LocationId, "ix_goods_receipt_location");

            entity.HasIndex(e => e.OrderId, "ix_goods_receipt_order");

            entity.HasIndex(e => e.ReceivedBy, "ix_goods_receipt_receiver");

            entity.Property(e => e.ReceiptId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("receipt_id");
            entity.Property(e => e.DeliveryNoteNo)
                .HasMaxLength(50)
                .HasColumnName("delivery_note_no");
            entity.Property(e => e.InspectedBy).HasColumnName("inspected_by");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.ReceiptNo)
                .HasMaxLength(24)
                .HasColumnName("receipt_no");
            entity.Property(e => e.ReceivedBy).HasColumnName("received_by");
            entity.Property(e => e.ReceivedOn).HasColumnName("received_on");

            entity.HasOne(d => d.InspectedByNavigation).WithMany(p => p.GoodsReceiptInspectedByNavigations)
                .HasForeignKey(d => d.InspectedBy)
                .HasConstraintName("goods_receipt_inspected_by_fkey");

            entity.HasOne(d => d.Order).WithMany(p => p.GoodsReceipts)
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("goods_receipt_order_id_fkey");

            entity.HasOne(d => d.ReceivedByNavigation).WithMany(p => p.GoodsReceiptReceivedByNavigations)
                .HasForeignKey(d => d.ReceivedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("goods_receipt_received_by_fkey");
        });

        modelBuilder.Entity<GoodsReceiptLine>(entity =>
        {
            entity.HasKey(e => e.ReceiptLineId).HasName("goods_receipt_line_pkey");

            entity.ToTable("goods_receipt_line", "purchasing");

            entity.HasIndex(e => e.MovementId, "goods_receipt_line_movement_id_key").IsUnique();

            entity.HasIndex(e => new { e.ReceiptId, e.LineNo }, "goods_receipt_line_receipt_id_line_no_key").IsUnique();

            entity.HasIndex(e => new { e.ReceiptLineId, e.OrderId, e.ItemId }, "goods_receipt_line_receipt_line_id_order_id_item_id_key").IsUnique();

            entity.HasIndex(e => e.OrderLineId, "ix_goods_receipt_line_order");

            entity.Property(e => e.ReceiptLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("receipt_line_id");
            entity.Property(e => e.AcceptedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("accepted_quantity");
            entity.Property(e => e.BilledQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("billed_quantity");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'RECEIPT'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.OrderLineId).HasColumnName("order_line_id");
            entity.Property(e => e.ReceiptId).HasColumnName("receipt_id");
            entity.Property(e => e.RejectedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("rejected_quantity");
            entity.Property(e => e.RejectionReason).HasColumnName("rejection_reason");
            entity.Property(e => e.ReturnedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("returned_quantity");

            entity.HasOne(d => d.PurchaseOrderLine).WithMany(p => p.GoodsReceiptLines)
                .HasPrincipalKey(p => new { p.OrderLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.OrderLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("receipt_line_matches_order");

            entity.HasOne(d => d.GoodsReceipt).WithMany(p => p.GoodsReceiptLines)
                .HasPrincipalKey(p => new { p.ReceiptId, p.OrderId, p.LocationId })
                .HasForeignKey(d => new { d.ReceiptId, d.OrderId, d.LocationId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("receipt_line_matches_receipt");
        });

        modelBuilder.Entity<Item>(entity =>
        {
            entity.HasKey(e => e.ItemId).HasName("item_pkey");

            entity.ToTable("item", "core");

            entity.HasIndex(e => e.ItemCode, "item_item_code_key").IsUnique();

            entity.HasIndex(e => e.CategoryCode, "ix_item_category");

            entity.HasIndex(e => e.UnitCode, "ix_item_unit");

            entity.Property(e => e.ItemId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("item_id");
            entity.Property(e => e.CategoryCode)
                .HasMaxLength(20)
                .HasColumnName("category_code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsConsumable).HasColumnName("is_consumable");
            entity.Property(e => e.IsManufacturable).HasColumnName("is_manufacturable");
            entity.Property(e => e.IsPurchasable).HasColumnName("is_purchasable");
            entity.Property(e => e.IsSellable).HasColumnName("is_sellable");
            entity.Property(e => e.IsSerialized).HasColumnName("is_serialized");
            entity.Property(e => e.ItemCode)
                .HasMaxLength(20)
                .HasColumnName("item_code");
            entity.Property(e => e.ItemName)
                .HasMaxLength(150)
                .HasColumnName("item_name");
            entity.Property(e => e.LeadTimeDays).HasColumnName("lead_time_days");
            entity.Property(e => e.ListPrice)
                .HasPrecision(12, 2)
                .HasColumnName("list_price");
            entity.Property(e => e.ReorderLevel)
                .HasPrecision(12, 3)
                .HasColumnName("reorder_level");
            entity.Property(e => e.StandardCost)
                .HasPrecision(12, 2)
                .HasColumnName("standard_cost");
            entity.Property(e => e.UnitCode)
                .HasMaxLength(10)
                .HasColumnName("unit_code");
        });

        modelBuilder.Entity<ItemSupplier>(entity =>
        {
            entity.HasKey(e => new { e.ItemId, e.SupplierId }).HasName("item_supplier_pkey");

            entity.ToTable("item_supplier", "purchasing");

            entity.HasIndex(e => e.SupplierId, "ix_item_supplier_supplier");

            entity.HasIndex(e => e.ItemId, "one_preferred_supplier")
                .IsUnique()
                .HasFilter("is_preferred");

            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.IsPreferred).HasColumnName("is_preferred");
            entity.Property(e => e.LeadTimeDays).HasColumnName("lead_time_days");
            entity.Property(e => e.MinOrderQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("min_order_quantity");
            entity.Property(e => e.SupplierItemCode)
                .HasMaxLength(40)
                .HasColumnName("supplier_item_code");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(12, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.Item).WithOne(p => p.ItemSupplier)
                .HasForeignKey<ItemSupplier>(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("item_supplier_item_id_fkey");

            entity.HasOne(d => d.Supplier).WithMany(p => p.ItemSuppliers)
                .HasForeignKey(d => d.SupplierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("item_supplier_supplier_id_fkey");
        });

        modelBuilder.Entity<PurchaseOrder>(entity =>
        {
            entity.HasKey(e => e.OrderId).HasName("purchase_order_pkey");

            entity.ToTable("purchase_order", "purchasing");

            entity.HasIndex(e => e.ApprovedBy, "ix_purchase_order_approver");

            entity.HasIndex(e => e.CreatedBy, "ix_purchase_order_creator");

            entity.HasIndex(e => e.SupplierId, "ix_purchase_order_supplier");

            entity.HasIndex(e => new { e.OrderId, e.SupplierId, e.CurrencyCode }, "purchase_order_order_id_supplier_id_currency_code_key").IsUnique();

            entity.HasIndex(e => e.OrderNo, "purchase_order_order_no_key").IsUnique();

            entity.Property(e => e.OrderId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("order_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.ExpectedOn).HasColumnName("expected_on");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.OrderNo)
                .HasMaxLength(24)
                .HasColumnName("order_no");
            entity.Property(e => e.OrderedOn).HasColumnName("ordered_on");
            entity.Property(e => e.PaymentTermsDays).HasColumnName("payment_terms_days");
            entity.Property(e => e.ShippingAddress).HasColumnName("shipping_address");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.PurchaseOrderApprovedByNavigations)
                .HasForeignKey(d => d.ApprovedBy)
                .HasConstraintName("purchase_order_approved_by_fkey");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.PurchaseOrderCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_order_created_by_fkey");

            entity.HasOne(d => d.Supplier).WithMany(p => p.PurchaseOrders)
                .HasForeignKey(d => d.SupplierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_order_supplier_id_fkey");
        });

        modelBuilder.Entity<PurchaseOrderLine>(entity =>
        {
            entity.HasKey(e => e.OrderLineId).HasName("purchase_order_line_pkey");

            entity.ToTable("purchase_order_line", "purchasing");

            entity.HasIndex(e => e.ItemId, "ix_purchase_order_line_item");

            entity.HasIndex(e => e.RequisitionLineId, "ix_purchase_order_line_requisition");

            entity.HasIndex(e => new { e.OrderId, e.LineNo }, "purchase_order_line_order_id_line_no_key").IsUnique();

            entity.HasIndex(e => new { e.OrderLineId, e.OrderId, e.ItemId }, "purchase_order_line_order_line_id_order_id_item_id_key").IsUnique();

            entity.Property(e => e.OrderLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("order_line_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.ReceivedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("received_quantity");
            entity.Property(e => e.RequisitionLineId).HasColumnName("requisition_line_id");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(12, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.Item).WithMany(p => p.PurchaseOrderLines)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_order_line_item_id_fkey");

            entity.HasOne(d => d.Order).WithMany(p => p.PurchaseOrderLines)
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_order_line_order_id_fkey");

            entity.HasOne(d => d.PurchaseRequisitionLine).WithMany(p => p.PurchaseOrderLines)
                .HasPrincipalKey(p => new { p.RequisitionLineId, p.ItemId })
                .HasForeignKey(d => new { d.RequisitionLineId, d.ItemId })
                .HasConstraintName("order_matches_requisition");
        });

        modelBuilder.Entity<PurchaseRequisition>(entity =>
        {
            entity.HasKey(e => e.RequisitionId).HasName("purchase_requisition_pkey");

            entity.ToTable("purchase_requisition", "purchasing");

            entity.HasIndex(e => e.ApprovedBy, "ix_requisition_approver");

            entity.HasIndex(e => e.DepartmentId, "ix_requisition_department");

            entity.HasIndex(e => e.ProductionPlanId, "ix_requisition_plan");

            entity.HasIndex(e => e.RequestedBy, "ix_requisition_requester");

            entity.HasIndex(e => e.RequisitionNo, "purchase_requisition_requisition_no_key").IsUnique();

            entity.Property(e => e.RequisitionId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("requisition_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.Priority)
                .HasMaxLength(10)
                .HasDefaultValueSql("'MEDIUM'::character varying")
                .HasColumnName("priority");
            entity.Property(e => e.ProductionPlanId).HasColumnName("production_plan_id");
            entity.Property(e => e.RequestedBy).HasColumnName("requested_by");
            entity.Property(e => e.RequestedOn).HasColumnName("requested_on");
            entity.Property(e => e.RequiredBy).HasColumnName("required_by");
            entity.Property(e => e.RequisitionNo)
                .HasMaxLength(24)
                .HasColumnName("requisition_no");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.PurchaseRequisitionApprovedByNavigations)
                .HasForeignKey(d => d.ApprovedBy)
                .HasConstraintName("purchase_requisition_approved_by_fkey");

            entity.HasOne(d => d.Department).WithMany(p => p.PurchaseRequisitions)
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_requisition_department_id_fkey");

            entity.HasOne(d => d.RequestedByNavigation).WithMany(p => p.PurchaseRequisitionRequestedByNavigations)
                .HasForeignKey(d => d.RequestedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_requisition_requested_by_fkey");
        });

        modelBuilder.Entity<PurchaseRequisitionLine>(entity =>
        {
            entity.HasKey(e => e.RequisitionLineId).HasName("purchase_requisition_line_pkey");

            entity.ToTable("purchase_requisition_line", "purchasing");

            entity.HasIndex(e => e.ItemId, "ix_requisition_line_item");

            entity.HasIndex(e => new { e.RequisitionId, e.LineNo }, "purchase_requisition_line_requisition_id_line_no_key").IsUnique();

            entity.HasIndex(e => new { e.RequisitionLineId, e.ItemId }, "purchase_requisition_line_requisition_line_id_item_id_key").IsUnique();

            entity.Property(e => e.RequisitionLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("requisition_line_id");
            entity.Property(e => e.EstimatedUnitCost)
                .HasPrecision(12, 2)
                .HasColumnName("estimated_unit_cost");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.RequisitionId).HasColumnName("requisition_id");

            entity.HasOne(d => d.Item).WithMany(p => p.PurchaseRequisitionLines)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("purchase_requisition_line_item_id_fkey");

            entity.HasOne(d => d.Requisition).WithMany(p => p.PurchaseRequisitionLines)
                .HasForeignKey(d => d.RequisitionId)
                .HasConstraintName("purchase_requisition_line_requisition_id_fkey");
        });

        modelBuilder.Entity<PurchaseReturn>(entity =>
        {
            entity.HasKey(e => e.ReturnId).HasName("purchase_return_pkey");

            entity.ToTable("purchase_return", "purchasing");

            entity.HasIndex(e => e.CreditNoteId, "ix_purchase_return_credit_note");

            entity.HasIndex(e => e.ReceiptLineId, "ix_purchase_return_receipt");

            entity.HasIndex(e => e.MovementId, "purchase_return_movement_id_key").IsUnique();

            entity.Property(e => e.ReturnId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("return_id");
            entity.Property(e => e.CreditNoteId).HasColumnName("credit_note_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'PURCHASE_RETURN'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.ReceiptLineId).HasColumnName("receipt_line_id");

            entity.HasOne(d => d.SupplierCreditNote).WithMany(p => p.PurchaseReturns)
                .HasPrincipalKey(p => new { p.CreditNoteId, p.OrderId })
                .HasForeignKey(d => new { d.CreditNoteId, d.OrderId })
                .HasConstraintName("return_matches_credit_note");

            entity.HasOne(d => d.GoodsReceiptLine).WithMany(p => p.PurchaseReturns)
                .HasPrincipalKey(p => new { p.ReceiptLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.ReceiptLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("return_matches_receipt");
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.HasKey(e => e.SupplierId).HasName("supplier_pkey");

            entity.ToTable("supplier", "core");

            entity.HasIndex(e => e.SupplierCode, "supplier_supplier_code_key").IsUnique();

            entity.HasIndex(e => e.TaxNumber, "supplier_tax_number_key").IsUnique();

            entity.Property(e => e.SupplierId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("supplier_id");
            entity.Property(e => e.Address)
                .HasMaxLength(250)
                .HasColumnName("address");
            entity.Property(e => e.City)
                .HasMaxLength(50)
                .HasColumnName("city");
            entity.Property(e => e.ContactPerson)
                .HasMaxLength(100)
                .HasColumnName("contact_person");
            entity.Property(e => e.Email)
                .HasMaxLength(120)
                .HasColumnName("email");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.PaymentTermsDays).HasColumnName("payment_terms_days");
            entity.Property(e => e.Phone)
                .HasMaxLength(20)
                .HasColumnName("phone");
            entity.Property(e => e.SupplierCode)
                .HasMaxLength(10)
                .HasColumnName("supplier_code");
            entity.Property(e => e.SupplierName)
                .HasMaxLength(150)
                .HasColumnName("supplier_name");
            entity.Property(e => e.TaxNumber)
                .HasMaxLength(11)
                .HasColumnName("tax_number");
            entity.Property(e => e.TaxOffice)
                .HasMaxLength(60)
                .HasColumnName("tax_office");
        });

        modelBuilder.Entity<SupplierCreditNote>(entity =>
        {
            entity.HasKey(e => e.CreditNoteId).HasName("supplier_credit_note_pkey");

            entity.ToTable("supplier_credit_note", "purchasing");

            entity.HasIndex(e => e.RecordedBy, "ix_supplier_credit_note_employee");

            entity.HasIndex(e => e.InvoiceId, "ix_supplier_credit_note_invoice");

            entity.HasIndex(e => new { e.CreditNoteId, e.InvoiceId, e.SubtotalAmount, e.TaxAmount }, "supplier_credit_note_credit_note_id_invoice_id_subtotal_amo_key").IsUnique();

            entity.HasIndex(e => new { e.CreditNoteId, e.OrderId }, "supplier_credit_note_credit_note_id_order_id_key").IsUnique();

            entity.HasIndex(e => e.ReversesCreditNoteId, "supplier_credit_note_reverses_credit_note_id_key").IsUnique();

            entity.HasIndex(e => new { e.SupplierId, e.CreditNoteNo }, "supplier_credit_note_supplier_id_credit_note_no_key").IsUnique();

            entity.Property(e => e.CreditNoteId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("credit_note_id");
            entity.Property(e => e.CreditNoteNo)
                .HasMaxLength(50)
                .HasColumnName("credit_note_no");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.IssuedOn).HasColumnName("issued_on");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.ReversesCreditNoteId).HasColumnName("reverses_credit_note_id");
            entity.Property(e => e.SubtotalAmount)
                .HasPrecision(22, 2)
                .HasColumnName("subtotal_amount");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");
            entity.Property(e => e.TaxAmount)
                .HasPrecision(22, 2)
                .HasColumnName("tax_amount");

            entity.HasOne(d => d.RecordedByNavigation).WithMany(p => p.SupplierCreditNotes)
                .HasForeignKey(d => d.RecordedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("supplier_credit_note_recorded_by_fkey");

            entity.HasOne(d => d.SupplierInvoice).WithMany(p => p.SupplierCreditNotes)
                .HasPrincipalKey(p => new { p.InvoiceId, p.OrderId })
                .HasForeignKey(d => new { d.InvoiceId, d.OrderId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("credit_note_matches_invoice");

            entity.HasOne(d => d.SupplierCreditNoteNavigation).WithMany(p => p.InverseSupplierCreditNoteNavigation)
                .HasPrincipalKey(p => new { p.CreditNoteId, p.InvoiceId, p.SubtotalAmount, p.TaxAmount })
                .HasForeignKey(d => new { d.ReversesCreditNoteId, d.InvoiceId, d.SubtotalAmount, d.TaxAmount })
                .HasConstraintName("reversal_matches_credit_note");
        });

        modelBuilder.Entity<SupplierInvoice>(entity =>
        {
            entity.HasKey(e => e.InvoiceId).HasName("supplier_invoice_pkey");

            entity.ToTable("supplier_invoice", "purchasing");

            entity.HasIndex(e => e.ApprovedBy, "ix_supplier_invoice_approver");

            entity.HasIndex(e => e.OrderId, "ix_supplier_invoice_order");

            entity.HasIndex(e => e.RecordedBy, "ix_supplier_invoice_recorder");

            entity.HasIndex(e => new { e.InvoiceId, e.OrderId }, "supplier_invoice_invoice_id_order_id_key").IsUnique();

            entity.HasIndex(e => new { e.InvoiceId, e.SupplierId, e.CurrencyCode }, "supplier_invoice_invoice_id_supplier_id_currency_code_key").IsUnique();

            entity.HasIndex(e => new { e.SupplierId, e.InvoiceNo }, "supplier_invoice_number_used_once").HasFilter("((status)::text <> 'CANCELLED'::text)");

            entity.Property(e => e.InvoiceId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("invoice_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.CreditedAmount)
                .HasPrecision(22, 2)
                .HasColumnName("credited_amount");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.DueOn).HasColumnName("due_on");
            entity.Property(e => e.InvoiceNo)
                .HasMaxLength(50)
                .HasColumnName("invoice_no");
            entity.Property(e => e.IssuedOn).HasColumnName("issued_on");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.PaidAmount)
                .HasPrecision(22, 2)
                .HasColumnName("paid_amount");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.RefundedAmount)
                .HasPrecision(22, 2)
                .HasColumnName("refunded_amount");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'RECEIVED'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SubtotalAmount)
                .HasPrecision(22, 2)
                .HasColumnName("subtotal_amount");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");
            entity.Property(e => e.TaxAmount)
                .HasPrecision(22, 2)
                .HasColumnName("tax_amount");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(22, 2)
                .HasComputedColumnSql("(subtotal_amount + tax_amount)", true)
                .HasColumnName("total_amount");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.SupplierInvoiceApprovedByNavigations)
                .HasForeignKey(d => d.ApprovedBy)
                .HasConstraintName("supplier_invoice_approved_by_fkey");

            entity.HasOne(d => d.RecordedByNavigation).WithMany(p => p.SupplierInvoiceRecordedByNavigations)
                .HasForeignKey(d => d.RecordedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("supplier_invoice_recorded_by_fkey");

            entity.HasOne(d => d.PurchaseOrder).WithMany(p => p.SupplierInvoices)
                .HasPrincipalKey(p => new { p.OrderId, p.SupplierId, p.CurrencyCode })
                .HasForeignKey(d => new { d.OrderId, d.SupplierId, d.CurrencyCode })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("invoice_matches_order");
        });

        modelBuilder.Entity<SupplierInvoiceLine>(entity =>
        {
            entity.HasKey(e => e.InvoiceLineId).HasName("supplier_invoice_line_pkey");

            entity.ToTable("supplier_invoice_line", "purchasing");

            entity.HasIndex(e => e.ReceiptLineId, "ix_supplier_invoice_line_receipt");

            entity.HasIndex(e => new { e.InvoiceId, e.LineNo }, "supplier_invoice_line_invoice_id_line_no_key").IsUnique();

            entity.Property(e => e.InvoiceLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("invoice_line_id");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.ReceiptLineId).HasColumnName("receipt_line_id");
            entity.Property(e => e.TaxRate)
                .HasPrecision(5, 2)
                .HasColumnName("tax_rate");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(12, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.SupplierInvoice).WithMany(p => p.SupplierInvoiceLines)
                .HasPrincipalKey(p => new { p.InvoiceId, p.OrderId })
                .HasForeignKey(d => new { d.InvoiceId, d.OrderId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("invoice_line_matches_invoice");

            entity.HasOne(d => d.GoodsReceiptLine).WithMany(p => p.SupplierInvoiceLines)
                .HasPrincipalKey(p => new { p.ReceiptLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.ReceiptLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("invoice_line_matches_receipt");
        });

        modelBuilder.Entity<SupplierPayment>(entity =>
        {
            entity.HasKey(e => e.PaymentId).HasName("supplier_payment_pkey");

            entity.ToTable("supplier_payment", "purchasing");

            entity.HasIndex(e => e.RecordedBy, "ix_supplier_payment_employee");

            entity.HasIndex(e => e.SupplierId, "ix_supplier_payment_supplier");

            entity.HasIndex(e => new { e.PaymentId, e.SupplierId, e.CurrencyCode }, "supplier_payment_payment_id_supplier_id_currency_code_key").IsUnique();

            entity.HasIndex(e => new { e.PaymentId, e.SupplierId, e.CurrencyCode, e.PaymentType, e.Amount }, "supplier_payment_payment_id_supplier_id_currency_code_payme_key").IsUnique();

            entity.HasIndex(e => e.PaymentNo, "supplier_payment_payment_no_key").IsUnique();

            entity.HasIndex(e => e.ReversesPaymentId, "supplier_payment_reverses_payment_id_key").IsUnique();

            entity.Property(e => e.PaymentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("payment_id");
            entity.Property(e => e.AllocatedAmount)
                .HasPrecision(22, 2)
                .HasColumnName("allocated_amount");
            entity.Property(e => e.Amount)
                .HasPrecision(22, 2)
                .HasColumnName("amount");
            entity.Property(e => e.BankReference)
                .HasMaxLength(64)
                .HasColumnName("bank_reference");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.PaidOn).HasColumnName("paid_on");
            entity.Property(e => e.PaymentMethod)
                .HasMaxLength(15)
                .HasColumnName("payment_method");
            entity.Property(e => e.PaymentNo)
                .HasMaxLength(32)
                .HasColumnName("payment_no");
            entity.Property(e => e.PaymentType)
                .HasMaxLength(10)
                .HasDefaultValueSql("'PAYMENT'::character varying")
                .HasColumnName("payment_type");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.ReversesPaymentId).HasColumnName("reverses_payment_id");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");

            entity.HasOne(d => d.RecordedByNavigation).WithMany(p => p.SupplierPayments)
                .HasForeignKey(d => d.RecordedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("supplier_payment_recorded_by_fkey");

            entity.HasOne(d => d.Supplier).WithMany(p => p.SupplierPayments)
                .HasForeignKey(d => d.SupplierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("supplier_payment_supplier_id_fkey");

            entity.HasOne(d => d.SupplierPaymentNavigation).WithMany(p => p.InverseSupplierPaymentNavigation)
                .HasPrincipalKey(p => new { p.PaymentId, p.SupplierId, p.CurrencyCode, p.PaymentType, p.Amount })
                .HasForeignKey(d => new { d.ReversesPaymentId, d.SupplierId, d.CurrencyCode, d.PaymentType, d.Amount })
                .HasConstraintName("reversal_matches_payment");
        });

        modelBuilder.Entity<SupplierPaymentAllocation>(entity =>
        {
            entity.HasKey(e => e.AllocationId).HasName("supplier_payment_allocation_pkey");

            entity.ToTable("supplier_payment_allocation", "purchasing");

            entity.HasIndex(e => e.InvoiceId, "ix_payment_allocation_invoice");

            entity.HasIndex(e => e.PaymentId, "ix_payment_allocation_payment");

            entity.Property(e => e.AllocationId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("allocation_id");
            entity.Property(e => e.Amount)
                .HasPrecision(22, 2)
                .HasColumnName("amount");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.PaymentId).HasColumnName("payment_id");
            entity.Property(e => e.SupplierId).HasColumnName("supplier_id");

            entity.HasOne(d => d.SupplierInvoice).WithMany(p => p.SupplierPaymentAllocations)
                .HasPrincipalKey(p => new { p.InvoiceId, p.SupplierId, p.CurrencyCode })
                .HasForeignKey(d => new { d.InvoiceId, d.SupplierId, d.CurrencyCode })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("allocation_matches_invoice");

            entity.HasOne(d => d.SupplierPayment).WithMany(p => p.SupplierPaymentAllocations)
                .HasPrincipalKey(p => new { p.PaymentId, p.SupplierId, p.CurrencyCode })
                .HasForeignKey(d => new { d.PaymentId, d.SupplierId, d.CurrencyCode })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("allocation_matches_payment");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
