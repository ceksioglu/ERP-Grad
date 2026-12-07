using Erp.Shared.Commands;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Infrastructure;

/// <summary>
/// The real API, in memory, on the test class's own copy of the database.
/// Use it as a class fixture: <c>public sealed class MyTests(ErpApi api) : IClassFixture&lt;ErpApi&gt;</c>.
/// </summary>
public sealed class ErpApi(PostgresServer server) : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>The class's database, for checking what a request saved.</summary>
    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync() => ConnectionString = await server.CreateDatabaseAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Erp", ConnectionString);
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(TestAuthentication.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, null);
            // Endpoints that exist only in tests, to exercise the foundation (Foundation/TestApi).
            services.AddControllers().AddApplicationPart(typeof(ErpApi).Assembly);
            services.AddCommandHandlers(typeof(ErpApi).Assembly);
        });
    }

    /// <summary>A client signed in as an employee (sample data: 1 to 4 are active). Null for an anonymous client.</summary>
    public HttpClient Client(int? employeeId = 1, params string[] roles)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (employeeId is not null)
        {
            client.DefaultRequestHeaders.Add(TestAuthentication.EmployeeHeader, employeeId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            client.DefaultRequestHeaders.Add(TestAuthentication.RolesHeader, string.Join(',', roles));
        }
        return client;
    }

    /// <summary>Runs a query on the class's database and returns the first column of the first row.</summary>
    public async Task<T> QueryAsync<T>(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }
        return (T)Convert.ChangeType((await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Fails if any running total doesn't match its documents, or a stock movement lacks its document
    /// (database/tests/consistency-checks.sql). End every write test with it (backend-rules.md rule 8).
    /// </summary>
    public async Task AssertConsistentAsync()
    {
        var sql = await File.ReadAllTextAsync(Erp.Tests.Repository.PathTo("database", "tests", "consistency-checks.sql"), TestContext.Current.CancellationToken);
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        try
        {
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
        catch (PostgresException problem) when (problem.MessageText.StartsWith("Inconsistent data", StringComparison.Ordinal))
        {
            Assert.Fail(problem.MessageText);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await server.DropDatabaseAsync(ConnectionString);
    }
}
