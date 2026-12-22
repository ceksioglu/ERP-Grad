using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.Inventory.Data;

public partial class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<Item> Items { get; set; }

    public virtual DbSet<MovementType> MovementTypes { get; set; }

    public virtual DbSet<StockBalance> StockBalances { get; set; }

    public virtual DbSet<StockLocation> StockLocations { get; set; }

    public virtual DbSet<StockMovement> StockMovements { get; set; }

    public virtual DbSet<StockTransfer> StockTransfers { get; set; }

    public virtual DbSet<UnitOfMeasure> UnitOfMeasures { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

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

            entity.HasOne(d => d.UnitCodeNavigation).WithMany(p => p.Items)
                .HasForeignKey(d => d.UnitCode)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("item_unit_code_fkey");
        });

        modelBuilder.Entity<MovementType>(entity =>
        {
            entity.HasKey(e => e.MovementType1).HasName("movement_type_pkey");

            entity.ToTable("movement_type", "inventory");

            entity.HasIndex(e => new { e.MovementType1, e.Direction }, "movement_type_movement_type_direction_key").IsUnique();

            entity.Property(e => e.MovementType1)
                .HasMaxLength(20)
                .HasColumnName("movement_type");
            entity.Property(e => e.Direction).HasColumnName("direction");
            entity.Property(e => e.TypeName)
                .HasMaxLength(60)
                .HasColumnName("type_name");
        });

        modelBuilder.Entity<StockBalance>(entity =>
        {
            entity.HasKey(e => new { e.LocationId, e.ItemId }).HasName("stock_balance_pkey");

            entity.ToTable("stock_balance", "inventory");

            entity.HasIndex(e => e.ItemId, "ix_stock_balance_item");

            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.QuantityOnHand)
                .HasPrecision(15, 3)
                .HasColumnName("quantity_on_hand");

            entity.HasOne(d => d.Item).WithMany(p => p.StockBalances)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_balance_item_id_fkey");

            entity.HasOne(d => d.Location).WithMany(p => p.StockBalances)
                .HasForeignKey(d => d.LocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_balance_location_id_fkey");
        });

        modelBuilder.Entity<StockLocation>(entity =>
        {
            entity.HasKey(e => e.LocationId).HasName("stock_location_pkey");

            entity.ToTable("stock_location", "inventory");

            entity.HasIndex(e => e.LocationCode, "stock_location_location_code_key").IsUnique();

            entity.Property(e => e.LocationId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("location_id");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.LocationCode)
                .HasMaxLength(24)
                .HasColumnName("location_code");
            entity.Property(e => e.LocationName)
                .HasMaxLength(100)
                .HasColumnName("location_name");
            entity.Property(e => e.LocationType)
                .HasMaxLength(12)
                .HasColumnName("location_type");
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

            entity.HasOne(d => d.Location).WithMany(p => p.StockMovements)
                .HasForeignKey(d => d.LocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_movement_location_id_fkey");

            entity.HasOne(d => d.MovementTypeNavigation).WithMany(p => p.StockMovementMovementTypeNavigations)
                .HasForeignKey(d => d.MovementType)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_movement_movement_type_fkey");

            entity.HasOne(d => d.RecordedByNavigation).WithMany(p => p.StockMovements)
                .HasForeignKey(d => d.RecordedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("stock_movement_recorded_by_fkey");

            entity.HasOne(d => d.MovementType1).WithMany(p => p.StockMovementMovementType1s)
                .HasPrincipalKey(p => new { p.MovementType1, p.Direction })
                .HasForeignKey(d => new { d.MovementType, d.Direction })
                .HasConstraintName("direction_matches_type");

            entity.HasOne(d => d.StockMovementNavigation).WithMany(p => p.InverseStockMovementNavigation)
                .HasPrincipalKey(p => new { p.MovementId, p.LocationId, p.ItemId, p.Quantity, p.Direction })
                .HasForeignKey(d => new { d.ReversesMovementId, d.LocationId, d.ItemId, d.Quantity, d.ReversesDirection })
                .HasConstraintName("reversal_matches_original");
        });

        modelBuilder.Entity<StockTransfer>(entity =>
        {
            entity.HasKey(e => e.TransferId).HasName("stock_transfer_pkey");

            entity.ToTable("stock_transfer", "inventory");

            entity.HasIndex(e => e.InMovementId, "stock_transfer_in_movement_id_key").IsUnique();

            entity.HasIndex(e => e.OutMovementId, "stock_transfer_out_movement_id_key").IsUnique();

            entity.HasIndex(e => new { e.TransferId, e.ItemId }, "transfer_with_item").IsUnique();

            entity.Property(e => e.TransferId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("transfer_id");
            entity.Property(e => e.FromLocationId).HasColumnName("from_location_id");
            entity.Property(e => e.InMovementId).HasColumnName("in_movement_id");
            entity.Property(e => e.InType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'TRANSFER_IN'::character varying")
                .HasColumnName("in_type");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.OutMovementId).HasColumnName("out_movement_id");
            entity.Property(e => e.OutType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'TRANSFER_OUT'::character varying")
                .HasColumnName("out_type");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");
            entity.Property(e => e.ToLocationId).HasColumnName("to_location_id");

            entity.HasOne(d => d.StockMovement).WithMany(p => p.StockTransferStockMovements)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.InMovementId, d.InType, d.ToLocationId, d.ItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("transfer_matches_in");

            entity.HasOne(d => d.StockMovementNavigation).WithMany(p => p.StockTransferStockMovementNavigations)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.OutMovementId, d.OutType, d.FromLocationId, d.ItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("transfer_matches_out");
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
