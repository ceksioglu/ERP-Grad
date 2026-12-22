using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Data;

public partial class CoreDbContext : DbContext
{
    public CoreDbContext(DbContextOptions<CoreDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<ClosedPeriod> ClosedPeriods { get; set; }

    public virtual DbSet<Customer> Customers { get; set; }

    public virtual DbSet<Department> Departments { get; set; }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<Item> Items { get; set; }

    public virtual DbSet<ItemCategory> ItemCategories { get; set; }

    public virtual DbSet<Supplier> Suppliers { get; set; }

    public virtual DbSet<UnitOfMeasure> UnitOfMeasures { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<ClosedPeriod>(entity =>
        {
            entity.HasKey(e => e.ClosedPeriodId).HasName("closed_period_pkey");

            entity.ToTable("closed_period", "core");

            entity.HasIndex(e => e.ClosedThrough, "closed_period_closed_through_key").IsUnique();

            entity.HasIndex(e => e.ClosedBy, "ix_closed_period_closer");

            entity.Property(e => e.ClosedPeriodId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("closed_period_id");
            entity.Property(e => e.ClosedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("closed_at");
            entity.Property(e => e.ClosedBy).HasColumnName("closed_by");
            entity.Property(e => e.ClosedThrough).HasColumnName("closed_through");

            entity.HasOne(d => d.ClosedByNavigation).WithMany(p => p.ClosedPeriods)
                .HasForeignKey(d => d.ClosedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("closed_period_closed_by_fkey");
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

            entity.HasOne(d => d.CategoryCodeNavigation).WithMany(p => p.Items)
                .HasForeignKey(d => d.CategoryCode)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("item_category_code_fkey");

            entity.HasOne(d => d.UnitCodeNavigation).WithMany(p => p.Items)
                .HasForeignKey(d => d.UnitCode)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("item_unit_code_fkey");
        });

        modelBuilder.Entity<ItemCategory>(entity =>
        {
            entity.HasKey(e => e.CategoryCode).HasName("item_category_pkey");

            entity.ToTable("item_category", "core");

            entity.Property(e => e.CategoryCode)
                .HasMaxLength(20)
                .HasColumnName("category_code");
            entity.Property(e => e.CategoryName)
                .HasMaxLength(60)
                .HasColumnName("category_name");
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

        modelBuilder.Entity<UnitOfMeasure>(entity =>
        {
            entity.HasKey(e => e.UnitCode).HasName("unit_of_measure_pkey");

            entity.ToTable("unit_of_measure", "core");

            entity.Property(e => e.UnitCode)
                .HasMaxLength(10)
                .HasColumnName("unit_code");
            entity.Property(e => e.AllowsFractions).HasColumnName("allows_fractions");
            entity.Property(e => e.UnitName)
                .HasMaxLength(50)
                .HasColumnName("unit_name");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
