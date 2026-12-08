using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Erp.Core.Accounts;
using Erp.Core.Features.Users;
using Erp.IntegrationTests.Infrastructure;
using Erp.Shared.Queries;
using Erp.Shared.Users;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Erp.IntegrationTests.Core;

/// <summary>Signing in: tokens, wrong passwords and lockout, inactive employees (CORE-2, HR-9), revoked and forged tokens.</summary>
public sealed class SignInTests(ErpApi api) : IClassFixture<ErpApi>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> LoginAsync(string userName, string password, string language = "en-US")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { userName, password }) };
        request.Headers.Add("Accept-Language", language);
        return await api.Anonymous().SendAsync(request, Cancel);
    }

    private async Task<HttpResponseMessage> MeAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await api.Anonymous().SendAsync(request, Cancel);
    }

    [Fact]
    public async Task Development_users_exist_one_per_role_with_their_sample_employees()
    {
        var users = await api.LoginAs(ErpRoles.Admin).GetFromJsonAsync<Paged<UserDetails>>("/api/users?pageSize=200", Cancel);

        var development = users!.Items
            .Where(user => DevelopmentUsers.All.Any(account => account.UserName == user.UserName))
            .Select(user => (user.UserName, user.EmployeeNo, Role: string.Join(',', user.Roles)))
            .OrderBy(user => user.UserName, StringComparer.Ordinal);
        Assert.Equal(
            DevelopmentUsers.All.Select(account => (account.UserName, account.EmployeeNo, account.Role)).OrderBy(account => account.UserName, StringComparer.Ordinal),
            development);
    }

    [Fact]
    public async Task Login_returns_a_token_for_8_hours_that_names_the_account_its_employee_and_roles()
    {
        var login = await (await LoginAsync("production", ErpApi.Password)).ReadAsync<LoginResponse>();

        Assert.Equal("Bearer", login.TokenType);
        Assert.InRange(login.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(7.9), TimeSpan.FromHours(8));
        var me = await (await MeAsync(login.AccessToken)).ReadAsync<UserDetails>();
        Assert.Equal(("production", 3, "E-0003", "Mustafa Çelik"), (me.UserName, me.EmployeeId, me.EmployeeNo, me.EmployeeName));
        Assert.Equal([ErpRoles.Production], me.Roles);
    }

    [Theory]
    [InlineData("production", "Wrong-password-1")]
    [InlineData("nobody", ErpApi.Password)]
    public async Task Wrong_password_and_unknown_username_get_the_same_answer(string userName, string password)
    {
        var response = await LoginAsync(userName, password, "tr-TR");

        var problem = await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials");
        Assert.Equal("Kullanıcı adı veya parola hatalı.", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Wrong_passwords_sent_at_once_all_count_and_a_lockout_reveals_nothing_without_the_password()
    {
        var (user, _) = await api.CreateUserAsync(ErpRoles.Sales);

        var guesses = await Http.ParallelAsync(10, _ => LoginAsync(user.UserName, "Wrong-password-1"));
        var anotherGuess = await LoginAsync(user.UserName, "Wrong-password-1");
        var owner = await LoginAsync(user.UserName, ErpApi.Password);

        Assert.All(guesses, guess => Assert.Equal(HttpStatusCode.Unauthorized, guess.StatusCode));
        await anotherGuess.AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials"); // as for an unknown username
        await owner.AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked"); // the parallel guesses locked it
    }

    [Fact]
    public async Task Guessing_the_current_password_locks_the_account_too()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await (await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = "Wrong-password-1", newPassword = "New-password-1" }, Cancel))
                .AssertProblemAsync(HttpStatusCode.BadRequest, "current_password_wrong");
        }
        var right = await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = ErpApi.Password, newPassword = "New-password-1" }, Cancel);

        await right.AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");
        await (await LoginAsync(user.UserName, ErpApi.Password)).AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_until_an_admin_unlocks_it_or_time_passes()
    {
        var (user, _) = await api.CreateUserAsync(ErpRoles.Sales);

        var attempts = new List<int>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            attempts.Add((int)(await LoginAsync(user.UserName, "Wrong-password-1")).StatusCode);
        }

        Assert.Equal([401, 401, 401, 401, 401], attempts); // even the attempt that locks it: only the right password learns of a lockout
        await (await LoginAsync(user.UserName, ErpApi.Password)).AssertProblemAsync(HttpStatusCode.Forbidden, "account_locked");
        var admin = api.LoginAs(ErpRoles.Admin);
        var locked = await admin.GetFromJsonAsync<UserDetails>($"/api/users/{user.UserId}", Cancel);
        Assert.True(locked!.Locked);
        Assert.InRange(locked.LockedUntil!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));

        (await admin.PostAsync($"/api/users/{user.UserId}/unlock", null, Cancel)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user.UserName, ErpApi.Password)).StatusCode);
    }

    [Theory]
    [InlineData(false, "ACTIVE", 0)]    // deactivated
    [InlineData(true, "ON_LEAVE", 0)]   // HR-9
    [InlineData(true, "SUSPENDED", 0)]  // HR-9
    [InlineData(true, "ACTIVE", 10)]    // hired, but starts in ten days
    [Trait("Rule", "CORE-2")]
    [Trait("Rule", "HR-9")]
    public async Task Inactive_employee_cannot_sign_in(bool isActive, string employmentStatus, int startsInDays)
    {
        var employeeId = await api.CreateEmployeeAsync(isActive, employmentStatus, DateOnly.FromDateTime(DateTime.Today).AddDays(startsInDays));
        var (user, _) = await api.CreateUserAsync(employeeId, ErpRoles.Sales);

        var response = await LoginAsync(user.UserName, ErpApi.Password, "tr-TR");

        var problem = await response.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_not_active");
        Assert.Contains("aktif değil", problem.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("/api/auth/me")]
    [InlineData("/api/users")]
    public async Task Signed_in_endpoints_refuse_anonymous_callers(string path)
    {
        var response = await api.Anonymous().GetAsync(path, Cancel);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task Forged_expired_and_outdated_tokens_are_refused()
    {
        var me = await api.LoginAs(ErpRoles.Admin).GetFromJsonAsync<UserDetails>("/api/auth/me", Cancel);
        var stamp = await api.QueryAsync<string>("SELECT security_stamp FROM auth.user WHERE id = $1", me!.UserId);
        var now = DateTime.UtcNow;

        string Token(string key, DateTime expires, string? securityStamp) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "erp-grad",
            Audience = "erp-grad-api",
            IssuedAt = expires.AddHours(-8),
            NotBefore = expires.AddHours(-8),
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                [ErpClaims.UserId] = me.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [ErpClaims.EmployeeId] = me.EmployeeId,
                [ErpClaims.Role] = new[] { ErpRoles.Admin },
                [ErpClaims.SecurityStamp] = securityStamp ?? "not-the-stamp",
            },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Convert.FromBase64String(key)), SecurityAlgorithms.HmacSha256),
        });
        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

        Assert.Equal(HttpStatusCode.OK, (await MeAsync(Token(ErpApi.SigningKey, now.AddHours(1), stamp))).StatusCode); // the real thing
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(Token(otherKey, now.AddHours(1), stamp))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(Token(ErpApi.SigningKey, now.AddMinutes(-5), stamp))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(Token(ErpApi.SigningKey, now.AddHours(1), null))).StatusCode);
    }

    [Fact]
    public async Task Changing_your_password_ends_your_tokens()
    {
        var (user, client) = await api.CreateUserAsync(ErpRoles.Sales);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode);

        var wrong = await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = "Wrong-password-1", newPassword = "New-password-1" }, Cancel);
        var weak = await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = ErpApi.Password, newPassword = "weak" }, Cancel);
        var changed = await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = ErpApi.Password, newPassword = "New-password-1" }, Cancel);

        await wrong.AssertProblemAsync(HttpStatusCode.BadRequest, "current_password_wrong");
        await weak.AssertProblemAsync(HttpStatusCode.BadRequest, "password_too_weak");
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Cancel)).StatusCode); // the same token as before
        await (await LoginAsync(user.UserName, ErpApi.Password)).AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials");
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user.UserName, "New-password-1")).StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/password")]
    [InlineData("/api/users")]
    [InlineData("/api/users/1/reset-password")]
    public async Task Requests_with_a_password_refuse_an_Idempotency_Key(string path)
    {
        // The command runner keeps a hash of each request it saves a key for; a password must never be kept that way.
        var response = await api.LoginAs(ErpRoles.Admin).PostWithKeyAsync(path, new { userName = "admin", password = ErpApi.Password });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "idempotency_key_not_supported");
    }
}
