using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.Sales.Data;

public partial class SalesDbContext : DbContext
{
    public SalesDbContext(DbContextOptions<SalesDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<CreditNote> CreditNotes { get; set; }

    public virtual DbSet<Customer> Customers { get; set; }

    public virtual DbSet<CustomerInvoice> CustomerInvoices { get; set; }

    public virtual DbSet<CustomerInvoiceLine> CustomerInvoiceLines { get; set; }

    public virtual DbSet<CustomerPayment> CustomerPayments { get; set; }

    public virtual DbSet<Item> Items { get; set; }

    public virtual DbSet<SalesOrder> SalesOrders { get; set; }

    public virtual DbSet<SalesOrderLine> SalesOrderLines { get; set; }

    public virtual DbSet<SalesReturn> SalesReturns { get; set; }

    public virtual DbSet<Shipment> Shipments { get; set; }

    public virtual DbSet<ShipmentDocument> ShipmentDocuments { get; set; }

    public virtual DbSet<ShipmentDocumentReassignment> ShipmentDocumentReassignments { get; set; }

    public virtual DbSet<StockMovement> StockMovements { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<CreditNote>(entity =>
        {
            entity.HasKey(e => e.CreditNoteId).HasName("credit_note_pkey");

            entity.ToTable("credit_note", "sales");

            entity.HasIndex(e => new { e.CreditNoteId, e.InvoiceId, e.SubtotalAmount, e.TaxAmount }, "credit_note_credit_note_id_invoice_id_subtotal_amount_tax_a_key").IsUnique();

            entity.HasIndex(e => new { e.CreditNoteId, e.OrderId }, "credit_note_credit_note_id_order_id_key").IsUnique();

            entity.HasIndex(e => e.CreditNoteNo, "credit_note_credit_note_no_key").IsUnique();

            entity.HasIndex(e => e.ReversesCreditNoteId, "credit_note_reverses_credit_note_id_key").IsUnique();

            entity.HasIndex(e => e.IssuedBy, "ix_credit_note_employee");

            entity.HasIndex(e => e.InvoiceId, "ix_credit_note_invoice");

            entity.Property(e => e.CreditNoteId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("credit_note_id");
            entity.Property(e => e.CreditNoteNo)
                .HasMaxLength(24)
                .HasColumnName("credit_note_no");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.IssuedBy).HasColumnName("issued_by");
            entity.Property(e => e.IssuedOn).HasColumnName("issued_on");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.ReversesCreditNoteId).HasColumnName("reverses_credit_note_id");
            entity.Property(e => e.SubtotalAmount)
                .HasPrecision(22, 2)
                .HasColumnName("subtotal_amount");
            entity.Property(e => e.TaxAmount)
                .HasPrecision(22, 2)
                .HasColumnName("tax_amount");

            entity.HasOne(d => d.CustomerInvoice).WithMany(p => p.CreditNotes)
                .HasPrincipalKey(p => new { p.InvoiceId, p.OrderId })
                .HasForeignKey(d => new { d.InvoiceId, d.OrderId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("credit_note_matches_invoice");

            entity.HasOne(d => d.CreditNoteNavigation).WithMany(p => p.InverseCreditNoteNavigation)
                .HasPrincipalKey(p => new { p.CreditNoteId, p.InvoiceId, p.SubtotalAmount, p.TaxAmount })
                .HasForeignKey(d => new { d.ReversesCreditNoteId, d.InvoiceId, d.SubtotalAmount, d.TaxAmount })
                .HasConstraintName("reversal_matches_credit_note");
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.HasKey(e => e.CustomerId).HasName("customer_pkey");

            entity.ToTable("customer", "core");

            entity.HasIndex(e => e.CustomerCode, "customer_customer_code_key").IsUnique();

            entity.HasIndex(e => e.TaxNumber, "customer_tax_number_key").IsUnique();

            entity.Property(e => e.CustomerId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("customer_id");
            entity.Property(e => e.Address)
                .HasMaxLength(250)
                .HasColumnName("address");
            entity.Property(e => e.City)
                .HasMaxLength(50)
                .HasColumnName("city");
            entity.Property(e => e.ContactPerson)
                .HasMaxLength(100)
                .HasColumnName("contact_person");
            entity.Property(e => e.CreatedOn)
                .HasDefaultValueSql("CURRENT_DATE")
                .HasColumnName("created_on");
            entity.Property(e => e.CustomerCode)
                .HasMaxLength(10)
                .HasColumnName("customer_code");
            entity.Property(e => e.CustomerName)
                .HasMaxLength(150)
                .HasColumnName("customer_name");
            entity.Property(e => e.CustomerType)
                .HasMaxLength(10)
                .HasColumnName("customer_type");
            entity.Property(e => e.Email)
                .HasMaxLength(120)
                .HasColumnName("email");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Phone)
                .HasMaxLength(20)
                .HasColumnName("phone");
            entity.Property(e => e.TaxNumber)
                .HasMaxLength(11)
                .HasColumnName("tax_number");
            entity.Property(e => e.TaxOffice)
                .HasMaxLength(60)
                .HasColumnName("tax_office");
        });

        modelBuilder.Entity<CustomerInvoice>(entity =>
        {
            entity.HasKey(e => e.InvoiceId).HasName("customer_invoice_pkey");

            entity.ToTable("customer_invoice", "sales");

            entity.HasIndex(e => new { e.InvoiceId, e.OrderId }, "customer_invoice_invoice_id_order_id_key").IsUnique();

            entity.HasIndex(e => e.InvoiceNo, "customer_invoice_invoice_no_key").IsUnique();

            entity.HasIndex(e => e.IssuedBy, "ix_customer_invoice_employee");

            entity.HasIndex(e => e.OrderId, "ix_customer_invoice_order");

            entity.Property(e => e.InvoiceId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("invoice_id");
            entity.Property(e => e.CreditedAmount)
                .HasPrecision(22, 2)
                .HasColumnName("credited_amount");
            entity.Property(e => e.DueOn).HasColumnName("due_on");
            entity.Property(e => e.InvoiceNo)
                .HasMaxLength(24)
                .HasColumnName("invoice_no");
            entity.Property(e => e.IssuedBy).HasColumnName("issued_by");
            entity.Property(e => e.IssuedOn).HasColumnName("issued_on");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.PaidAmount)
                .HasPrecision(22, 2)
                .HasColumnName("paid_amount");
            entity.Property(e => e.RefundedAmount)
                .HasPrecision(22, 2)
                .HasColumnName("refunded_amount");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'ISSUED'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SubtotalAmount)
                .HasPrecision(22, 2)
                .HasColumnName("subtotal_amount");
            entity.Property(e => e.TaxAmount)
                .HasPrecision(22, 2)
                .HasColumnName("tax_amount");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(22, 2)
                .HasComputedColumnSql("(subtotal_amount + tax_amount)", true)
                .HasColumnName("total_amount");

            entity.HasOne(d => d.Order).WithMany(p => p.CustomerInvoices)
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("customer_invoice_order_id_fkey");
        });

        modelBuilder.Entity<CustomerInvoiceLine>(entity =>
        {
            entity.HasKey(e => e.InvoiceLineId).HasName("customer_invoice_line_pkey");

            entity.ToTable("customer_invoice_line", "sales");

            entity.HasIndex(e => new { e.InvoiceId, e.LineNo }, "customer_invoice_line_invoice_id_line_no_key").IsUnique();

            entity.HasIndex(e => e.OrderLineId, "ix_customer_invoice_line_order");

            entity.Property(e => e.InvoiceLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("invoice_line_id");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.OrderLineId).HasColumnName("order_line_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.TaxRate)
                .HasPrecision(5, 2)
                .HasColumnName("tax_rate");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(12, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.CustomerInvoice).WithMany(p => p.CustomerInvoiceLines)
                .HasPrincipalKey(p => new { p.InvoiceId, p.OrderId })
                .HasForeignKey(d => new { d.InvoiceId, d.OrderId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("invoice_line_matches_invoice");

            entity.HasOne(d => d.SalesOrderLine).WithMany(p => p.CustomerInvoiceLines)
                .HasPrincipalKey(p => new { p.OrderLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.OrderLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("invoice_line_matches_order");
        });

        modelBuilder.Entity<CustomerPayment>(entity =>
        {
            entity.HasKey(e => e.PaymentId).HasName("customer_payment_pkey");

            entity.ToTable("customer_payment", "sales");

            entity.HasIndex(e => new { e.PaymentId, e.InvoiceId, e.PaymentType, e.Amount }, "customer_payment_payment_id_invoice_id_payment_type_amount_key").IsUnique();

            entity.HasIndex(e => e.PaymentNo, "customer_payment_payment_no_key").IsUnique();

            entity.HasIndex(e => e.ReversesPaymentId, "customer_payment_reverses_payment_id_key").IsUnique();

            entity.HasIndex(e => e.RecordedBy, "ix_customer_payment_employee");

            entity.HasIndex(e => e.InvoiceId, "ix_customer_payment_invoice");

            entity.Property(e => e.PaymentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("payment_id");
            entity.Property(e => e.Amount)
                .HasPrecision(22, 2)
                .HasColumnName("amount");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.PaidOn).HasColumnName("paid_on");
            entity.Property(e => e.PaymentNo)
                .HasMaxLength(32)
                .HasColumnName("payment_no");
            entity.Property(e => e.PaymentType)
                .HasMaxLength(10)
                .HasDefaultValueSql("'PAYMENT'::character varying")
                .HasColumnName("payment_type");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.ReversesPaymentId).HasColumnName("reverses_payment_id");

            entity.HasOne(d => d.Invoice).WithMany(p => p.CustomerPayments)
                .HasForeignKey(d => d.InvoiceId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("customer_payment_invoice_id_fkey");

            entity.HasOne(d => d.CustomerPaymentNavigation).WithMany(p => p.InverseCustomerPaymentNavigation)
                .HasPrincipalKey(p => new { p.PaymentId, p.InvoiceId, p.PaymentType, p.Amount })
                .HasForeignKey(d => new { d.ReversesPaymentId, d.InvoiceId, d.PaymentType, d.Amount })
                .HasConstraintName("reversal_matches_payment");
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

        modelBuilder.Entity<SalesOrder>(entity =>
        {
            entity.HasKey(e => e.OrderId).HasName("sales_order_pkey");

            entity.ToTable("sales_order", "sales");

            entity.HasIndex(e => e.CustomerId, "ix_sales_order_customer");

            entity.HasIndex(e => e.CreatedBy, "ix_sales_order_employee");

            entity.HasIndex(e => e.OrderNo, "sales_order_order_no_key").IsUnique();

            entity.Property(e => e.OrderId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("order_id");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CurrencyCode)
                .HasMaxLength(3)
                .HasColumnName("currency_code");
            entity.Property(e => e.CustomerId).HasColumnName("customer_id");
            entity.Property(e => e.OrderNo)
                .HasMaxLength(24)
                .HasColumnName("order_no");
            entity.Property(e => e.OrderedOn).HasColumnName("ordered_on");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Customer).WithMany(p => p.SalesOrders)
                .HasForeignKey(d => d.CustomerId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("sales_order_customer_id_fkey");
        });

        modelBuilder.Entity<SalesOrderLine>(entity =>
        {
            entity.HasKey(e => e.OrderLineId).HasName("sales_order_line_pkey");

            entity.ToTable("sales_order_line", "sales");

            entity.HasIndex(e => e.ItemId, "ix_sales_order_line_item");

            entity.HasIndex(e => new { e.OrderId, e.LineNo }, "sales_order_line_order_id_line_no_key").IsUnique();

            entity.HasIndex(e => new { e.OrderLineId, e.ItemId }, "sales_order_line_order_line_id_item_id_key").IsUnique();

            entity.HasIndex(e => new { e.OrderLineId, e.OrderId, e.ItemId }, "sales_order_line_order_line_id_order_id_item_id_key").IsUnique();

            entity.Property(e => e.OrderLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("order_line_id");
            entity.Property(e => e.InvoicedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("invoiced_quantity");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.PlannedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("planned_quantity");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.ReturnedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("returned_quantity");
            entity.Property(e => e.ShippedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("shipped_quantity");
            entity.Property(e => e.TaxRate)
                .HasPrecision(5, 2)
                .HasColumnName("tax_rate");
            entity.Property(e => e.UnitPrice)
                .HasPrecision(12, 2)
                .HasColumnName("unit_price");

            entity.HasOne(d => d.Item).WithMany(p => p.SalesOrderLines)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("sales_order_line_item_id_fkey");

            entity.HasOne(d => d.Order).WithMany(p => p.SalesOrderLines)
                .HasForeignKey(d => d.OrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("sales_order_line_order_id_fkey");
        });

        modelBuilder.Entity<SalesReturn>(entity =>
        {
            entity.HasKey(e => e.ReturnId).HasName("sales_return_pkey");

            entity.ToTable("sales_return", "sales");

            entity.HasIndex(e => e.CreditNoteId, "ix_sales_return_credit_note");

            entity.HasIndex(e => e.OrderLineId, "ix_sales_return_order_line");

            entity.HasIndex(e => new { e.ReturnId, e.ItemId }, "return_with_item").IsUnique();

            entity.HasIndex(e => e.MovementId, "sales_return_movement_id_key").IsUnique();

            entity.Property(e => e.ReturnId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("return_id");
            entity.Property(e => e.CreditNoteId).HasColumnName("credit_note_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'SALE_RETURN'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.OrderLineId).HasColumnName("order_line_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");

            entity.HasOne(d => d.CreditNote).WithMany(p => p.SalesReturns)
                .HasPrincipalKey(p => new { p.CreditNoteId, p.OrderId })
                .HasForeignKey(d => new { d.CreditNoteId, d.OrderId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("return_matches_credit_note");

            entity.HasOne(d => d.SalesOrderLine).WithMany(p => p.SalesReturns)
                .HasPrincipalKey(p => new { p.OrderLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.OrderLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("return_matches_order");

            entity.HasOne(d => d.StockMovement).WithMany(p => p.SalesReturns)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.MovementId, d.MovementType, d.LocationId, d.ItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("return_matches_movement");
        });

        modelBuilder.Entity<Shipment>(entity =>
        {
            entity.HasKey(e => e.ShipmentId).HasName("shipment_pkey");

            entity.ToTable("shipment", "sales");

            entity.HasIndex(e => e.OrderLineId, "ix_shipment_order_line");

            entity.HasIndex(e => e.MovementId, "shipment_movement_id_key").IsUnique();

            entity.HasIndex(e => new { e.ShipmentId, e.ItemId }, "shipment_shipment_id_item_id_key").IsUnique();

            entity.Property(e => e.ShipmentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("shipment_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'SALE_ISSUE'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.OrderLineId).HasColumnName("order_line_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");

            entity.HasOne(d => d.SalesOrderLine).WithMany(p => p.Shipments)
                .HasPrincipalKey(p => new { p.OrderLineId, p.ItemId })
                .HasForeignKey(d => new { d.OrderLineId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("shipment_matches_order");

            entity.HasOne(d => d.StockMovement).WithMany(p => p.Shipments)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.MovementId, d.MovementType, d.LocationId, d.ItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("shipment_matches_movement");
        });

        modelBuilder.Entity<ShipmentDocument>(entity =>
        {
            entity.HasKey(e => e.DocumentId).HasName("shipment_document_pkey");

            entity.ToTable("shipment_document", "sales");

            entity.HasIndex(e => e.ShipmentId, "shipment_document_shipment_id_key").IsUnique();

            entity.Property(e => e.DocumentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("document_id");
            entity.Property(e => e.ActualQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("actual_quantity");
            entity.Property(e => e.CompletedBy).HasColumnName("completed_by");
            entity.Property(e => e.CompletedOn).HasColumnName("completed_on");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.OrderId).HasColumnName("order_id");
            entity.Property(e => e.OrderLineId).HasColumnName("order_line_id");
            entity.Property(e => e.PreparedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("prepared_quantity");
            entity.Property(e => e.ResponsibleEmployeeId).HasColumnName("responsible_employee_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");

            entity.HasOne(d => d.Shipment).WithOne(p => p.ShipmentDocument)
                .HasForeignKey<ShipmentDocument>(d => d.ShipmentId)
                .HasConstraintName("shipment_document_shipment_id_fkey");

            entity.HasOne(d => d.SalesOrderLine).WithMany(p => p.ShipmentDocuments)
                .HasPrincipalKey(p => new { p.OrderLineId, p.OrderId, p.ItemId })
                .HasForeignKey(d => new { d.OrderLineId, d.OrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("shipment_document_order_line_id_order_id_item_id_fkey");
        });

        modelBuilder.Entity<ShipmentDocumentReassignment>(entity =>
        {
            entity.HasKey(e => e.ReassignmentId).HasName("shipment_document_reassignment_pkey");

            entity.ToTable("shipment_document_reassignment", "sales");

            entity.HasIndex(e => new { e.DocumentId, e.ReassignmentId }, "ix_shipment_document_reassignment_document");

            entity.Property(e => e.ReassignmentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("reassignment_id");
            entity.Property(e => e.ChangedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("changed_at");
            entity.Property(e => e.ChangedBy).HasColumnName("changed_by");
            entity.Property(e => e.DocumentId).HasColumnName("document_id");
            entity.Property(e => e.NewEmployeeId).HasColumnName("new_employee_id");
            entity.Property(e => e.PreviousEmployeeId).HasColumnName("previous_employee_id");

            entity.HasOne(d => d.Document).WithMany(p => p.ShipmentDocumentReassignments)
                .HasForeignKey(d => d.DocumentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("shipment_document_reassignment_document_id_fkey");
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.HasKey(e => e.MovementId).HasName("stock_movement_pkey");

            entity.ToTable("stock_movement", "inventory");

            entity.HasIndex(e => e.RecordedBy, "ix_stock_movement_employee");

            entity.HasIndex(e => e.ItemId, "ix_stock_movement_item");

            entity.HasIndex(e => new { e.LocationId, e.ItemId, e.MovedOn }, "ix_stock_movement_stock");

            entity.HasIndex(e => e.MovementType, "ix_stock_movement_type");

            entity.HasIndex(e => new { e.MovementId, e.LocationId, e.ItemId, e.Quantity, e.Direction }, "stock_movement_movement_id_location_id_item_id_quantity_dir_key").IsUnique();

            entity.HasIndex(e => new { e.MovementId, e.MovementType, e.LocationId, e.ItemId, e.Quantity }, "stock_movement_movement_id_movement_type_location_id_item_i_key").IsUnique();

            entity.HasIndex(e => e.ReversesMovementId, "stock_movement_reverses_movement_id_key").IsUnique();

            entity.Property(e => e.MovementId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("movement_id");
            entity.Property(e => e.Direction)
                .IsRequired()
                .HasComputedColumnSql("\nCASE\n    WHEN ((movement_type)::text = ANY ((ARRAY['RECEIPT'::character varying, 'SALE_RETURN'::character varying, 'PROD_RETURN'::character varying, 'PROD_RECEIPT'::character varying, 'TRANSFER_IN'::character varying, 'ADJUSTMENT_IN'::character varying])::text[])) THEN 1\n    WHEN ((movement_type)::text = ANY ((ARRAY['PURCHASE_RETURN'::character varying, 'SALE_ISSUE'::character varying, 'PROD_ISSUE'::character varying, 'TRANSFER_OUT'::character varying, 'ADJUSTMENT_OUT'::character varying])::text[])) THEN '-1'::integer\n    ELSE NULL::integer\nEND", true)
                .HasColumnName("direction");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovedOn).HasColumnName("moved_on");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasColumnName("movement_type");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.RecordedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("recorded_at");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.ReversesDirection)
                .HasComputedColumnSql("\nCASE movement_type\n    WHEN 'REVERSAL_OUT'::text THEN 1\n    WHEN 'REVERSAL_IN'::text THEN '-1'::integer\n    ELSE NULL::integer\nEND", true)
                .HasColumnName("reverses_direction");
            entity.Property(e => e.ReversesMovementId).HasColumnName("reverses_movement_id");

            entity.HasOne(d => d.Item).WithMany(p => p.StockMovements)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_movement_item_id_fkey");

            entity.HasOne(d => d.StockMovementNavigation).WithMany(p => p.InverseStockMovementNavigation)
                .HasPrincipalKey(p => new { p.MovementId, p.LocationId, p.ItemId, p.Quantity, p.Direction })
                .HasForeignKey(d => new { d.ReversesMovementId, d.LocationId, d.ItemId, d.Quantity, d.ReversesDirection })
                .HasConstraintName("reversal_matches_original");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
