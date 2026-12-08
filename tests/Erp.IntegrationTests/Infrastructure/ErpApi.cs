using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Erp.Core.Accounts;
using Erp.Core.Features.Users;
using Erp.Shared.Commands;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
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
    /// <summary>The password of the development users (admin, sales, production, purchasing, hr) in tests.</summary>
    public const string Password = "Test-password-1";

    /// <summary>The key that signs access tokens in this test run, for tests that make their own tokens.</summary>
    public static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    /// <summary>The class's database, for checking what a request saved.</summary>
    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync() => ConnectionString = await server.CreateDatabaseAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Erp", ConnectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("DevelopmentUsers:Password", Password); // the API creates the development users at startup
        builder.ConfigureTestServices(services =>
        {
            // Password hashing is slow on purpose. Tests sign in all the time and needn't be.
            services.Configure<PasswordHasherOptions>(options => options.IterationCount = 1_000);
            // Endpoints that exist only in tests, to exercise the foundation (Foundation/TestApi).
            services.AddControllers().AddApplicationPart(typeof(ErpApi).Assembly);
            services.AddCommandHandlers(typeof(ErpApi).Assembly);
        });
    }

    /// <summary>A client that isn't signed in.</summary>
    public HttpClient Anonymous() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>
    /// A client signed in as the development user with this role (ErpRoles). Their employees: Admin 1 (E-0001),
    /// Sales 2, Production 3, Purchasing 4, HR 6. It signs in with a real login on its first request.
    /// </summary>
    public HttpClient LoginAs(string role) => SignedIn(DevelopmentUsers.For(role).UserName, Password);

    /// <summary>A client signed in with this username and password, on its first request.</summary>
    public HttpClient SignedIn(string userName, string password) => CreateDefaultClient(new SignIn(this, userName, password));

    /// <summary>Signs in through POST /api/auth/login and returns the access token, or fails the test.</summary>
    public async Task<string> TokenAsync(string userName, string password)
    {
        var response = await Anonymous().PostAsJsonAsync("/api/auth/login", new { userName, password }, TestContext.Current.CancellationToken);
        return (await response.ReadAsync<LoginResponse>()).AccessToken;
    }

    /// <summary>
    /// A new employee (core.employee and hr.employment), for tests that change an account or an employee's status.
    /// Defaults to an active employee hired a year ago.
    /// </summary>
    public async Task<int> CreateEmployeeAsync(bool isActive = true, string employmentStatus = "ACTIVE", DateOnly? hiredOn = null)
    {
        var number = $"T{Random.Shared.Next(1_000_000_000):D9}";
        var employeeId = await QueryAsync<int>(
            "INSERT INTO core.employee (employee_no, first_name, last_name, is_active) VALUES ($1, 'Test', $1, $2) RETURNING employee_id",
            number, isActive);
        await ExecuteAsync(
            "INSERT INTO hr.employment (employee_id, hired_on, status) VALUES ($1, $2, $3)",
            employeeId, hiredOn ?? DateOnly.FromDateTime(DateTime.Today).AddYears(-1), employmentStatus);
        return employeeId;
    }

    /// <summary>
    /// An account for a new active employee, created by admin through the API. Its password is <see cref="Password"/>.
    /// Returns the account and a client signed in as it.
    /// </summary>
    public async Task<(UserDetails User, HttpClient Client)> CreateUserAsync(params string[] roles) =>
        await CreateUserAsync(await CreateEmployeeAsync(), roles);

    /// <summary>An account for this employee, created by admin through the API. Its password is <see cref="Password"/>.</summary>
    public async Task<(UserDetails User, HttpClient Client)> CreateUserAsync(int employeeId, params string[] roles)
    {
        var userName = $"user{employeeId.ToString(CultureInfo.InvariantCulture)}";
        var response = await LoginAs(Erp.Shared.Users.ErpRoles.Admin).PostAsJsonAsync("/api/users",
            new NewUser(userName, employeeId, Password, roles), TestContext.Current.CancellationToken);
        return (await response.ReadAsync<UserDetails>(), SignedIn(userName, Password));
    }

    /// <summary>Runs SQL on the class's database, for example to change an employee's status behind the API's back.</summary>
    public async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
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

    /// <summary>Adds the access token to each request, signing in on the first one.</summary>
    private sealed class SignIn(ErpApi api, string userName, string password) : DelegatingHandler
    {
        private readonly Lazy<Task<string>> token = new(() => api.TokenAsync(userName, password));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token.Value);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await server.DropDatabaseAsync(ConnectionString);
    }
}
