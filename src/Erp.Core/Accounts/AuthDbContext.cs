using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Erp.Core.Accounts;

/// <summary>
/// ASP.NET Identity's tables, in the auth schema with snake_case names like the rest of the database.
/// Not generated from the database: database/schema/08-auth.sql was generated once from this model,
/// and later changes go through a migration in database/migrations, like every other table.
/// </summary>
public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<int>, int>(options)
{
    public const string Schema = "auth";

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        builder.Entity<AppUser>(user =>
        {
            user.ToTable("user");
            user.HasIndex(u => u.NormalizedUserName).IsUnique().HasDatabaseName("user_normalized_user_name_key");
            user.HasIndex(u => u.NormalizedEmail).HasDatabaseName("ix_user_normalized_email");
            user.HasIndex(u => u.EmployeeId).IsUnique().HasDatabaseName("user_employee_id_key");
        });
        builder.Entity<IdentityRole<int>>(role =>
        {
            role.ToTable("role");
            role.HasIndex(r => r.NormalizedName).IsUnique().HasDatabaseName("role_normalized_name_key");
        });
        builder.Entity<IdentityUserRole<int>>().ToTable("user_role");
        builder.Entity<IdentityUserClaim<int>>().ToTable("user_claim");
        builder.Entity<IdentityUserLogin<int>>().ToTable("user_login");
        builder.Entity<IdentityUserToken<int>>().ToTable("user_token");
        builder.Entity<IdentityRoleClaim<int>>().ToTable("role_claim");
    }
}
