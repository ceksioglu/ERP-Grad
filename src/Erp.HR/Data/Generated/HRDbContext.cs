using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Erp.HR.Data;

public partial class HRDbContext : DbContext
{
    public HRDbContext(DbContextOptions<HRDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Assignment> Assignments { get; set; }

    public virtual DbSet<Department> Departments { get; set; }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<Employment> Employments { get; set; }

    public virtual DbSet<EmploymentStatusEvent> EmploymentStatusEvents { get; set; }

    public virtual DbSet<Position> Positions { get; set; }

    public virtual DbSet<Salary> Salaries { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Assignment>(entity =>
        {
            entity.HasKey(e => e.AssignmentId).HasName("assignment_pkey");

            entity.ToTable("assignment", "hr");

            entity.HasIndex(e => e.DepartmentId, "ix_assignment_department");

            entity.HasIndex(e => e.PositionId, "ix_assignment_position");

            entity.HasIndex(e => e.SupervisorAssignmentId, "ix_assignment_supervisor");

            entity.Property(e => e.AssignmentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("assignment_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.EmploymentId).HasColumnName("employment_id");
            entity.Property(e => e.EndsOn).HasColumnName("ends_on");
            entity.Property(e => e.PositionId).HasColumnName("position_id");
            entity.Property(e => e.StartsOn).HasColumnName("starts_on");
            entity.Property(e => e.SupervisorAssignmentId).HasColumnName("supervisor_assignment_id");

            entity.HasOne(d => d.Department).WithMany(p => p.Assignments)
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("assignment_department_id_fkey");

            entity.HasOne(d => d.Employment).WithMany(p => p.Assignments)
                .HasForeignKey(d => d.EmploymentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("assignment_employment_id_fkey");

            entity.HasOne(d => d.Position).WithMany(p => p.Assignments)
                .HasForeignKey(d => d.PositionId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("assignment_position_id_fkey");

            entity.HasOne(d => d.SupervisorAssignment).WithMany(p => p.InverseSupervisorAssignment)
                .HasForeignKey(d => d.SupervisorAssignmentId)
                .HasConstraintName("assignment_supervisor_assignment_id_fkey");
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

        modelBuilder.Entity<Employment>(entity =>
        {
            entity.HasKey(e => e.EmploymentId).HasName("employment_pkey");

            entity.ToTable("employment", "hr");

            entity.Property(e => e.EmploymentId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("employment_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.HiredOn).HasColumnName("hired_on");
            entity.Property(e => e.LeavingReason)
                .HasMaxLength(12)
                .HasColumnName("leaving_reason");
            entity.Property(e => e.LeftOn).HasColumnName("left_on");
            entity.Property(e => e.Status)
                .HasMaxLength(12)
                .HasDefaultValueSql("'ACTIVE'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.Employee).WithMany(p => p.Employments)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("employment_employee_id_fkey");
        });

        modelBuilder.Entity<EmploymentStatusEvent>(entity =>
        {
            entity.HasKey(e => e.StatusEventId).HasName("employment_status_event_pkey");

            entity.ToTable("employment_status_event", "hr");

            entity.HasIndex(e => e.ActorEmployeeId, "ix_employment_status_event_actor");

            entity.HasIndex(e => new { e.EmploymentId, e.OccurredAt, e.StatusEventId }, "ix_employment_status_event_period_order").IsDescending(false, true, true);

            entity.Property(e => e.StatusEventId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("status_event_id");
            entity.Property(e => e.ActorEmployeeId).HasColumnName("actor_employee_id");
            entity.Property(e => e.EmploymentId).HasColumnName("employment_id");
            entity.Property(e => e.NewStatus)
                .HasMaxLength(12)
                .HasColumnName("new_status");
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");
            entity.Property(e => e.PreviousStatus)
                .HasMaxLength(12)
                .HasColumnName("previous_status");

            entity.HasOne(d => d.ActorEmployee).WithMany(p => p.EmploymentStatusEvents)
                .HasForeignKey(d => d.ActorEmployeeId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("employment_status_event_actor_employee_id_fkey");

            entity.HasOne(d => d.Employment).WithMany(p => p.EmploymentStatusEvents)
                .HasForeignKey(d => d.EmploymentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("employment_status_event_employment_id_fkey");
        });

        modelBuilder.Entity<Position>(entity =>
        {
            entity.HasKey(e => e.PositionId).HasName("position_pkey");

            entity.ToTable("position", "hr");

            entity.HasIndex(e => e.PositionCode, "position_position_code_key").IsUnique();

            entity.Property(e => e.PositionId)
                .UseIdentityAlwaysColumn()
                .HasColumnName("position_id");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.PositionCode)
                .HasMaxLength(20)
                .HasColumnName("position_code");
            entity.Property(e => e.PositionTitle)
                .HasMaxLength(150)
                .HasColumnName("position_title");
        });

        modelBuilder.Entity<Salary>(entity =>
        {
            entity.HasKey(e => new { e.EmploymentId, e.StartsOn }).HasName("salary_pkey");

            entity.ToTable("salary", "hr");

            entity.Property(e => e.EmploymentId).HasColumnName("employment_id");
            entity.Property(e => e.StartsOn).HasColumnName("starts_on");
            entity.Property(e => e.MonthlySalary)
                .HasPrecision(12, 2)
                .HasColumnName("monthly_salary");

            entity.HasOne(d => d.Employment).WithMany(p => p.Salaries)
                .HasForeignKey(d => d.EmploymentId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("salary_employment_id_fkey");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
