using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.Manufacturing.Data;

public partial class ManufacturingDbContext : DbContext
{
    public ManufacturingDbContext(DbContextOptions<ManufacturingDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Bom> Boms { get; set; }

    public virtual DbSet<BomLine> BomLines { get; set; }

    public virtual DbSet<Department> Departments { get; set; }

    public virtual DbSet<Item> Items { get; set; }

    public virtual DbSet<ItemUnit> ItemUnits { get; set; }

    public virtual DbSet<ItemUnitReturn> ItemUnitReturns { get; set; }

    public virtual DbSet<ItemUnitTransfer> ItemUnitTransfers { get; set; }

    public virtual DbSet<MaterialMovement> MaterialMovements { get; set; }

    public virtual DbSet<MaterialRequirement> MaterialRequirements { get; set; }

    public virtual DbSet<PlanStockSnapshot> PlanStockSnapshots { get; set; }

    public virtual DbSet<ProductionOrder> ProductionOrders { get; set; }

    public virtual DbSet<ProductionOrderComponent> ProductionOrderComponents { get; set; }

    public virtual DbSet<ProductionOrderOperation> ProductionOrderOperations { get; set; }

    public virtual DbSet<ProductionPlan> ProductionPlans { get; set; }

    public virtual DbSet<ProductionPlanLine> ProductionPlanLines { get; set; }

    public virtual DbSet<ProductionReceipt> ProductionReceipts { get; set; }

    public virtual DbSet<Routing> Routings { get; set; }

    public virtual DbSet<RoutingOperation> RoutingOperations { get; set; }

    public virtual DbSet<SalesOrder> SalesOrders { get; set; }

    public virtual DbSet<SalesOrderLine> SalesOrderLines { get; set; }

    public virtual DbSet<SalesReturn> SalesReturns { get; set; }

    public virtual DbSet<Shipment> Shipments { get; set; }

    public virtual DbSet<StockBalance> StockBalances { get; set; }

    public virtual DbSet<StockLocation> StockLocations { get; set; }

    public virtual DbSet<StockMovement> StockMovements { get; set; }

    public virtual DbSet<StockTransfer> StockTransfers { get; set; }

    public virtual DbSet<UnitOfMeasure> UnitOfMeasures { get; set; }

    public virtual DbSet<WorkCenter> WorkCenters { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Bom>(entity =>
        {
            entity.HasKey(e => e.BomId).HasName("bom_pkey");

            entity.ToTable("bom", "engineering");

            entity.HasIndex(e => new { e.BomId, e.ItemId }, "bom_bom_id_item_id_key").IsUnique();

            entity.HasIndex(e => new { e.ItemId, e.Revision }, "bom_item_id_revision_key").IsUnique();

            entity.HasIndex(e => e.ApprovedBy, "ix_bom_approver");

            entity.Property(e => e.BomId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("bom_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.BaseQuantity)
                .HasPrecision(12, 3)
                .HasDefaultValue(1m)
                .HasColumnName("base_quantity");
            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.Revision)
                .HasMaxLength(10)
                .HasColumnName("revision");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Item).WithMany(p => p.Boms)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("bom_item_id_fkey");
        });

        modelBuilder.Entity<BomLine>(entity =>
        {
            entity.HasKey(e => e.BomLineId).HasName("bom_line_pkey");

            entity.ToTable("bom_line", "engineering");

            entity.HasIndex(e => new { e.BomId, e.ComponentItemId }, "bom_line_bom_id_component_item_id_key").IsUnique();

            entity.HasIndex(e => new { e.BomId, e.LineNo }, "bom_line_bom_id_line_no_key").IsUnique();

            entity.HasIndex(e => e.ComponentItemId, "ix_bom_line_component");

            entity.Property(e => e.BomLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("bom_line_id");
            entity.Property(e => e.BomId).HasColumnName("bom_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.QuantityPer)
                .HasPrecision(14, 4)
                .HasColumnName("quantity_per");
            entity.Property(e => e.ScrapPercent)
                .HasPrecision(5, 2)
                .HasColumnName("scrap_percent");

            entity.HasOne(d => d.Bom).WithMany(p => p.BomLines)
                .HasForeignKey(d => d.BomId)
                .HasConstraintName("bom_line_bom_id_fkey");

            entity.HasOne(d => d.ComponentItem).WithMany(p => p.BomLines)
                .HasForeignKey(d => d.ComponentItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("bom_line_component_item_id_fkey");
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

        modelBuilder.Entity<ItemUnit>(entity =>
        {
            entity.HasKey(e => e.ItemUnitId).HasName("item_unit_pkey");

            entity.ToTable("item_unit", "production");

            entity.HasIndex(e => new { e.ItemId, e.SerialNumber }, "item_unit_item_id_serial_number_key").IsUnique();

            entity.HasIndex(e => new { e.LocationId, e.ItemId }, "ix_item_unit_location");

            entity.HasIndex(e => e.ProductionOrderId, "ix_item_unit_order");

            entity.HasIndex(e => e.ProductionReceiptId, "ix_item_unit_receipt");

            entity.HasIndex(e => e.ShipmentId, "ix_item_unit_shipment");

            entity.HasIndex(e => new { e.ItemUnitId, e.ItemId }, "unit_with_item").IsUnique();

            entity.Property(e => e.ItemUnitId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("item_unit_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocatedSince).HasColumnName("located_since");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.ProductionOrderId).HasColumnName("production_order_id");
            entity.Property(e => e.ProductionReceiptId).HasColumnName("production_receipt_id");
            entity.Property(e => e.SerialNumber)
                .HasMaxLength(40)
                .HasColumnName("serial_number");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'IN_STOCK'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Location).WithMany(p => p.ItemUnits)
                .HasForeignKey(d => d.LocationId)
                .HasConstraintName("item_unit_location_id_fkey");

            entity.HasOne(d => d.ProductionOrder).WithMany(p => p.ItemUnits)
                .HasPrincipalKey(p => new { p.ProductionOrderId, p.ItemId })
                .HasForeignKey(d => new { d.ProductionOrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("unit_matches_order");

            entity.HasOne(d => d.Shipment).WithMany(p => p.ItemUnits)
                .HasPrincipalKey(p => new { p.ShipmentId, p.ItemId })
                .HasForeignKey(d => new { d.ShipmentId, d.ItemId })
                .HasConstraintName("unit_matches_shipment");

            entity.HasOne(d => d.ProductionReceipt).WithMany(p => p.ItemUnits)
                .HasPrincipalKey(p => new { p.ProductionReceiptId, p.ProductionOrderId, p.ItemId })
                .HasForeignKey(d => new { d.ProductionReceiptId, d.ProductionOrderId, d.ItemId })
                .HasConstraintName("unit_matches_receipt");
        });

        modelBuilder.Entity<ItemUnitReturn>(entity =>
        {
            entity.HasKey(e => new { e.ReturnId, e.ItemUnitId }).HasName("item_unit_return_pkey");

            entity.ToTable("item_unit_return", "production");

            entity.HasIndex(e => e.ItemUnitId, "ix_item_unit_return_unit");

            entity.HasIndex(e => new { e.ShipmentId, e.ItemUnitId }, "unit_returned_once_per_shipment").IsUnique();

            entity.Property(e => e.ReturnId).HasColumnName("return_id");
            entity.Property(e => e.ItemUnitId).HasColumnName("item_unit_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.ShipmentId).HasColumnName("shipment_id");

            entity.HasOne(d => d.ItemUnit).WithMany(p => p.ItemUnitReturns)
                .HasPrincipalKey(p => new { p.ItemUnitId, p.ItemId })
                .HasForeignKey(d => new { d.ItemUnitId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("returned_unit_matches_unit");

            entity.HasOne(d => d.SalesReturn).WithMany(p => p.ItemUnitReturns)
                .HasPrincipalKey(p => new { p.ReturnId, p.ItemId })
                .HasForeignKey(d => new { d.ReturnId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("returned_unit_matches_return");

            entity.HasOne(d => d.Shipment).WithMany(p => p.ItemUnitReturns)
                .HasPrincipalKey(p => new { p.ShipmentId, p.ItemId })
                .HasForeignKey(d => new { d.ShipmentId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("returned_unit_matches_shipment");
        });

        modelBuilder.Entity<ItemUnitTransfer>(entity =>
        {
            entity.HasKey(e => new { e.TransferId, e.ItemUnitId }).HasName("item_unit_transfer_pkey");

            entity.ToTable("item_unit_transfer", "production");

            entity.HasIndex(e => e.ItemUnitId, "ix_item_unit_transfer_unit");

            entity.Property(e => e.TransferId).HasColumnName("transfer_id");
            entity.Property(e => e.ItemUnitId).HasColumnName("item_unit_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");

            entity.HasOne(d => d.ItemUnit).WithMany(p => p.ItemUnitTransfers)
                .HasPrincipalKey(p => new { p.ItemUnitId, p.ItemId })
                .HasForeignKey(d => new { d.ItemUnitId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("moved_unit_matches_unit");

            entity.HasOne(d => d.StockTransfer).WithMany(p => p.ItemUnitTransfers)
                .HasPrincipalKey(p => new { p.TransferId, p.ItemId })
                .HasForeignKey(d => new { d.TransferId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("moved_unit_matches_transfer");
        });

        modelBuilder.Entity<MaterialMovement>(entity =>
        {
            entity.HasKey(e => e.MaterialMovementId).HasName("material_movement_pkey");

            entity.ToTable("material_movement", "production");

            entity.HasIndex(e => new { e.ProductionOrderId, e.ComponentItemId }, "ix_material_movement_order");

            entity.HasIndex(e => e.MovementId, "material_movement_movement_id_key").IsUnique();

            entity.Property(e => e.MaterialMovementId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("material_movement_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'PROD_ISSUE'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.ProductionOrderId).HasColumnName("production_order_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");

            entity.HasOne(d => d.ProductionOrderComponent).WithMany(p => p.MaterialMovements)
                .HasPrincipalKey(p => new { p.ProductionOrderId, p.ComponentItemId })
                .HasForeignKey(d => new { d.ProductionOrderId, d.ComponentItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("material_matches_order");

            entity.HasOne(d => d.StockMovement).WithMany(p => p.MaterialMovements)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.MovementId, d.MovementType, d.LocationId, d.ComponentItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("material_matches_movement");
        });

        modelBuilder.Entity<MaterialRequirement>(entity =>
        {
            entity.HasKey(e => e.MaterialRequirementId).HasName("material_requirement_pkey");

            entity.ToTable("material_requirement", "planning");

            entity.HasIndex(e => e.ComponentItemId, "ix_material_requirement_component");

            entity.HasIndex(e => new { e.ProductionPlanLineId, e.ComponentItemId }, "material_requirement_production_plan_line_id_component_item_key").IsUnique();

            entity.Property(e => e.MaterialRequirementId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("material_requirement_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.GrossRequirement)
                .HasPrecision(14, 4)
                .HasColumnName("gross_requirement");
            entity.Property(e => e.NeededByDate).HasColumnName("needed_by_date");
            entity.Property(e => e.ProductionPlanLineId).HasColumnName("production_plan_line_id");

            entity.HasOne(d => d.ComponentItem).WithMany(p => p.MaterialRequirements)
                .HasForeignKey(d => d.ComponentItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("material_requirement_component_item_id_fkey");

            entity.HasOne(d => d.ProductionPlanLine).WithMany(p => p.MaterialRequirements)
                .HasForeignKey(d => d.ProductionPlanLineId)
                .HasConstraintName("material_requirement_production_plan_line_id_fkey");
        });

        modelBuilder.Entity<PlanStockSnapshot>(entity =>
        {
            entity.HasKey(e => new { e.ProductionPlanId, e.ItemId }).HasName("plan_stock_snapshot_pkey");

            entity.ToTable("plan_stock_snapshot", "planning");

            entity.HasIndex(e => e.ItemId, "ix_plan_stock_snapshot_item");

            entity.Property(e => e.ProductionPlanId).HasColumnName("production_plan_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.ClaimedQuantity)
                .HasPrecision(15, 4)
                .HasColumnName("claimed_quantity");
            entity.Property(e => e.OnHandQuantity)
                .HasPrecision(15, 3)
                .HasColumnName("on_hand_quantity");

            entity.HasOne(d => d.Item).WithMany(p => p.PlanStockSnapshots)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("plan_stock_snapshot_item_id_fkey");

            entity.HasOne(d => d.ProductionPlan).WithMany(p => p.PlanStockSnapshots)
                .HasForeignKey(d => d.ProductionPlanId)
                .HasConstraintName("plan_stock_snapshot_production_plan_id_fkey");
        });

        modelBuilder.Entity<ProductionOrder>(entity =>
        {
            entity.HasKey(e => e.ProductionOrderId).HasName("production_order_pkey");

            entity.ToTable("production_order", "production");

            entity.HasIndex(e => e.BomId, "ix_production_order_bom");

            entity.HasIndex(e => e.ResponsibleEmployeeId, "ix_production_order_employee");

            entity.HasIndex(e => e.ItemId, "ix_production_order_item");

            entity.HasIndex(e => e.ProductionPlanLineId, "ix_production_order_plan_line");

            entity.HasIndex(e => e.RoutingId, "ix_production_order_routing");

            entity.HasIndex(e => e.OrderNo, "production_order_order_no_key").IsUnique();

            entity.HasIndex(e => new { e.ProductionOrderId, e.BomId }, "production_order_production_order_id_bom_id_key").IsUnique();

            entity.HasIndex(e => new { e.ProductionOrderId, e.ItemId }, "production_order_production_order_id_item_id_key").IsUnique();

            entity.HasIndex(e => new { e.ProductionOrderId, e.RoutingId }, "production_order_production_order_id_routing_id_key").IsUnique();

            entity.Property(e => e.ProductionOrderId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_order_id");
            entity.Property(e => e.ActualFinishDate).HasColumnName("actual_finish_date");
            entity.Property(e => e.ActualStartDate).HasColumnName("actual_start_date");
            entity.Property(e => e.BomId).HasColumnName("bom_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.OrderNo)
                .HasMaxLength(20)
                .HasColumnName("order_no");
            entity.Property(e => e.PlannedFinishDate).HasColumnName("planned_finish_date");
            entity.Property(e => e.PlannedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("planned_quantity");
            entity.Property(e => e.PlannedStartDate).HasColumnName("planned_start_date");
            entity.Property(e => e.ProductionPlanLineId).HasColumnName("production_plan_line_id");
            entity.Property(e => e.ReceivedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("received_quantity");
            entity.Property(e => e.ResponsibleEmployeeId).HasColumnName("responsible_employee_id");
            entity.Property(e => e.RoutingId).HasColumnName("routing_id");
            entity.Property(e => e.Status)
                .HasMaxLength(12)
                .HasDefaultValueSql("'PLANNED'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Item).WithMany(p => p.ProductionOrders)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("production_order_item_id_fkey");

            entity.HasOne(d => d.Bom).WithMany(p => p.ProductionOrders)
                .HasPrincipalKey(p => new { p.BomId, p.ItemId })
                .HasForeignKey(d => new { d.BomId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("order_matches_bom");

            entity.HasOne(d => d.ProductionPlanLine).WithMany(p => p.ProductionOrders)
                .HasPrincipalKey(p => new { p.ProductionPlanLineId, p.ItemId })
                .HasForeignKey(d => new { d.ProductionPlanLineId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("order_matches_plan_line");

            entity.HasOne(d => d.Routing).WithMany(p => p.ProductionOrders)
                .HasPrincipalKey(p => new { p.RoutingId, p.ItemId })
                .HasForeignKey(d => new { d.RoutingId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("order_matches_routing");
        });

        modelBuilder.Entity<ProductionOrderComponent>(entity =>
        {
            entity.HasKey(e => e.ProductionOrderComponentId).HasName("production_order_component_pkey");

            entity.ToTable("production_order_component", "production");

            entity.HasIndex(e => new { e.BomId, e.ComponentItemId }, "ix_order_component_bom_line");

            entity.HasIndex(e => new { e.ProductionOrderId, e.ComponentItemId }, "production_order_component_production_order_id_component_it_key").IsUnique();

            entity.Property(e => e.ProductionOrderComponentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_order_component_id");
            entity.Property(e => e.BomId).HasColumnName("bom_id");
            entity.Property(e => e.ComponentItemId).HasColumnName("component_item_id");
            entity.Property(e => e.IssuedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("issued_quantity");
            entity.Property(e => e.ProductionOrderId).HasColumnName("production_order_id");
            entity.Property(e => e.RequiredQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("required_quantity");

            entity.HasOne(d => d.BomLine).WithMany(p => p.ProductionOrderComponents)
                .HasPrincipalKey(p => new { p.BomId, p.ComponentItemId })
                .HasForeignKey(d => new { d.BomId, d.ComponentItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("component_matches_bom");

            entity.HasOne(d => d.ProductionOrder).WithMany(p => p.ProductionOrderComponents)
                .HasPrincipalKey(p => new { p.ProductionOrderId, p.BomId })
                .HasForeignKey(d => new { d.ProductionOrderId, d.BomId })
                .HasConstraintName("component_matches_order");
        });

        modelBuilder.Entity<ProductionOrderOperation>(entity =>
        {
            entity.HasKey(e => e.ProductionOrderOperationId).HasName("production_order_operation_pkey");

            entity.ToTable("production_order_operation", "production");

            entity.HasIndex(e => e.OperatorId, "ix_order_operation_operator");

            entity.HasIndex(e => e.RoutingOperationId, "ix_order_operation_routing");

            entity.HasIndex(e => new { e.ProductionOrderId, e.RoutingOperationId }, "production_order_operation_production_order_id_routing_oper_key").IsUnique();

            entity.Property(e => e.ProductionOrderOperationId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_order_operation_id");
            entity.Property(e => e.OperatorId).HasColumnName("operator_id");
            entity.Property(e => e.PlannedRunMinutes)
                .HasPrecision(10, 2)
                .HasColumnName("planned_run_minutes");
            entity.Property(e => e.PlannedSetupMinutes)
                .HasPrecision(10, 2)
                .HasColumnName("planned_setup_minutes");
            entity.Property(e => e.ProductionOrderId).HasColumnName("production_order_id");
            entity.Property(e => e.RoutingId).HasColumnName("routing_id");
            entity.Property(e => e.RoutingOperationId).HasColumnName("routing_operation_id");
            entity.Property(e => e.Status)
                .HasMaxLength(12)
                .HasDefaultValueSql("'WAITING'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.ProductionOrder).WithMany(p => p.ProductionOrderOperations)
                .HasPrincipalKey(p => new { p.ProductionOrderId, p.RoutingId })
                .HasForeignKey(d => new { d.ProductionOrderId, d.RoutingId })
                .HasConstraintName("operation_matches_order");

            entity.HasOne(d => d.RoutingOperation).WithMany(p => p.ProductionOrderOperations)
                .HasPrincipalKey(p => new { p.RoutingOperationId, p.RoutingId })
                .HasForeignKey(d => new { d.RoutingOperationId, d.RoutingId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("operation_matches_routing");
        });

        modelBuilder.Entity<ProductionPlan>(entity =>
        {
            entity.HasKey(e => e.ProductionPlanId).HasName("production_plan_pkey");

            entity.ToTable("production_plan", "planning");

            entity.HasIndex(e => e.ApprovedBy, "ix_production_plan_approver");

            entity.HasIndex(e => e.CreatedBy, "ix_production_plan_creator");

            entity.HasIndex(e => e.PlanNo, "production_plan_plan_no_key").IsUnique();

            entity.Property(e => e.ProductionPlanId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_plan_id");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.PeriodEnd).HasColumnName("period_end");
            entity.Property(e => e.PeriodStart).HasColumnName("period_start");
            entity.Property(e => e.PlanName)
                .HasMaxLength(150)
                .HasColumnName("plan_name");
            entity.Property(e => e.PlanNo)
                .HasMaxLength(20)
                .HasColumnName("plan_no");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");
        });

        modelBuilder.Entity<ProductionPlanLine>(entity =>
        {
            entity.HasKey(e => e.ProductionPlanLineId).HasName("production_plan_line_pkey");

            entity.ToTable("production_plan_line", "planning");

            entity.HasIndex(e => e.ItemId, "ix_plan_line_item");

            entity.HasIndex(e => e.SalesOrderLineId, "ix_plan_line_sale");

            entity.HasIndex(e => new { e.ProductionPlanId, e.LineNo }, "production_plan_line_production_plan_id_line_no_key").IsUnique();

            entity.HasIndex(e => new { e.ProductionPlanLineId, e.ItemId }, "production_plan_line_production_plan_line_id_item_id_key").IsUnique();

            entity.Property(e => e.ProductionPlanLineId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_plan_line_id");
            entity.Property(e => e.AssignedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("assigned_quantity");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LineNo).HasColumnName("line_no");
            entity.Property(e => e.PlannedFinishDate).HasColumnName("planned_finish_date");
            entity.Property(e => e.PlannedQuantity)
                .HasPrecision(12, 3)
                .HasColumnName("planned_quantity");
            entity.Property(e => e.PlannedStartDate).HasColumnName("planned_start_date");
            entity.Property(e => e.ProductionPlanId).HasColumnName("production_plan_id");
            entity.Property(e => e.SalesOrderLineId).HasColumnName("sales_order_line_id");

            entity.HasOne(d => d.Item).WithMany(p => p.ProductionPlanLines)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("production_plan_line_item_id_fkey");

            entity.HasOne(d => d.ProductionPlan).WithMany(p => p.ProductionPlanLines)
                .HasForeignKey(d => d.ProductionPlanId)
                .HasConstraintName("production_plan_line_production_plan_id_fkey");

            entity.HasOne(d => d.SalesOrderLine).WithMany(p => p.ProductionPlanLines)
                .HasPrincipalKey(p => new { p.OrderLineId, p.ItemId })
                .HasForeignKey(d => new { d.SalesOrderLineId, d.ItemId })
                .HasConstraintName("plan_line_matches_sale");
        });

        modelBuilder.Entity<ProductionReceipt>(entity =>
        {
            entity.HasKey(e => e.ProductionReceiptId).HasName("production_receipt_pkey");

            entity.ToTable("production_receipt", "production");

            entity.HasIndex(e => e.InspectedBy, "ix_production_receipt_inspector");

            entity.HasIndex(e => e.ProductionOrderId, "ix_production_receipt_order");

            entity.HasIndex(e => e.MovementId, "production_receipt_movement_id_key").IsUnique();

            entity.HasIndex(e => new { e.ProductionReceiptId, e.ProductionOrderId, e.ItemId }, "receipt_with_order_and_item").IsUnique();

            entity.Property(e => e.ProductionReceiptId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("production_receipt_id");
            entity.Property(e => e.InspectedBy).HasColumnName("inspected_by");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.LocationId).HasColumnName("location_id");
            entity.Property(e => e.MovementId).HasColumnName("movement_id");
            entity.Property(e => e.MovementType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'PROD_RECEIPT'::character varying")
                .HasColumnName("movement_type");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.ProductionOrderId).HasColumnName("production_order_id");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 3)
                .HasColumnName("quantity");

            entity.HasOne(d => d.ProductionOrder).WithMany(p => p.ProductionReceipts)
                .HasPrincipalKey(p => new { p.ProductionOrderId, p.ItemId })
                .HasForeignKey(d => new { d.ProductionOrderId, d.ItemId })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("receipt_matches_order");

            entity.HasOne(d => d.StockMovement).WithMany(p => p.ProductionReceipts)
                .HasPrincipalKey(p => new { p.MovementId, p.MovementType, p.LocationId, p.ItemId, p.Quantity })
                .HasForeignKey(d => new { d.MovementId, d.MovementType, d.LocationId, d.ItemId, d.Quantity })
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("receipt_matches_movement");
        });

        modelBuilder.Entity<Routing>(entity =>
        {
            entity.HasKey(e => e.RoutingId).HasName("routing_pkey");

            entity.ToTable("routing", "engineering");

            entity.HasIndex(e => new { e.ItemId, e.Revision }, "routing_item_id_revision_key").IsUnique();

            entity.HasIndex(e => new { e.RoutingId, e.ItemId }, "routing_routing_id_item_id_key").IsUnique();

            entity.Property(e => e.RoutingId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("routing_id");
            entity.Property(e => e.ItemId).HasColumnName("item_id");
            entity.Property(e => e.Revision)
                .HasMaxLength(10)
                .HasColumnName("revision");
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValueSql("'DRAFT'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Item).WithMany(p => p.Routings)
                .HasForeignKey(d => d.ItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("routing_item_id_fkey");
        });

        modelBuilder.Entity<RoutingOperation>(entity =>
        {
            entity.HasKey(e => e.RoutingOperationId).HasName("routing_operation_pkey");

            entity.ToTable("routing_operation", "engineering");

            entity.HasIndex(e => e.WorkCenterId, "ix_routing_operation_work_center");

            entity.HasIndex(e => new { e.RoutingId, e.OperationNo }, "routing_operation_routing_id_operation_no_key").IsUnique();

            entity.HasIndex(e => new { e.RoutingOperationId, e.RoutingId }, "routing_operation_routing_operation_id_routing_id_key").IsUnique();

            entity.Property(e => e.RoutingOperationId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("routing_operation_id");
            entity.Property(e => e.OperationName)
                .HasMaxLength(100)
                .HasColumnName("operation_name");
            entity.Property(e => e.OperationNo).HasColumnName("operation_no");
            entity.Property(e => e.RoutingId).HasColumnName("routing_id");
            entity.Property(e => e.RunMinutesPerUnit)
                .HasPrecision(8, 2)
                .HasColumnName("run_minutes_per_unit");
            entity.Property(e => e.SetupMinutes)
                .HasPrecision(8, 2)
                .HasColumnName("setup_minutes");
            entity.Property(e => e.WorkCenterId).HasColumnName("work_center_id");

            entity.HasOne(d => d.Routing).WithMany(p => p.RoutingOperations)
                .HasForeignKey(d => d.RoutingId)
                .HasConstraintName("routing_operation_routing_id_fkey");

            entity.HasOne(d => d.WorkCenter).WithMany(p => p.RoutingOperations)
                .HasForeignKey(d => d.WorkCenterId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("routing_operation_work_center_id_fkey");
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

        modelBuilder.Entity<WorkCenter>(entity =>
        {
            entity.HasKey(e => e.WorkCenterId).HasName("work_center_pkey");

            entity.ToTable("work_center", "engineering");

            entity.HasIndex(e => e.DepartmentId, "ix_work_center_department");

            entity.HasIndex(e => e.WorkCenterCode, "work_center_work_center_code_key").IsUnique();

            entity.Property(e => e.WorkCenterId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("work_center_id");
            entity.Property(e => e.CapacityHoursPerDay)
                .HasPrecision(5, 2)
                .HasColumnName("capacity_hours_per_day");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.HourlyRate)
                .HasPrecision(10, 2)
                .HasColumnName("hourly_rate");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.WorkCenterCode)
                .HasMaxLength(15)
                .HasColumnName("work_center_code");
            entity.Property(e => e.WorkCenterName)
                .HasMaxLength(100)
                .HasColumnName("work_center_name");

            entity.HasOne(d => d.Department).WithMany(p => p.WorkCenters)
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("work_center_department_id_fkey");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
