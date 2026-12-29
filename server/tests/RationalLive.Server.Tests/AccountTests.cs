using System.Net;
using System.Net.Http.Json;

namespace RationalLive.Server.Tests;

public sealed class AccountTests : IDisposable
{
    private readonly TestServer _server = new();
    public void Dispose() => _server.Dispose();

    private Task<HttpResponseMessage> Login(string username, string password) =>
        _server.CreateClient().PostAsJsonAsync("/api/login", new { username, password });

    [Fact]
    public async Task Admin_calls_need_the_key()
    {
        var client = _server.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/customers")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Api-Key", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _server.Admin().GetAsync("/api/admin/customers")).StatusCode);
    }

    [Fact]
    public async Task Login_ignores_username_case_but_checks_the_password()
    {
        await _server.AddCustomer("Acme");
        Assert.Equal(HttpStatusCode.OK, (await Login(" acme ", "password1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("acme", "Password1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("nobody", "password1")).StatusCode);
    }

    [Fact]
    public async Task Duplicate_usernames_and_short_passwords_are_refused()
    {
        await _server.AddCustomer("Acme");
        var admin = _server.Admin();
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/admin/customers", new { username = "ACME", password = "password1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/admin/customers", new { username = "other", password = "short" })).StatusCode);
    }

    [Fact]
    public async Task Repeated_wrong_passwords_block_login_for_a_while()
    {
        await _server.AddCustomer("acme");
        for (var i = 0; i < LoginThrottle.MaxPerAccount; i++) await Login("acme", "wrong");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login("acme", "password1")).StatusCode);
        _server.Clock.Now += TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.OK, (await Login("acme", "password1")).StatusCode);
    }

    [Fact]
    public async Task Messages_need_a_valid_session()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _server.CreateClient().GetAsync("/api/messages")).StatusCode);
        await _server.AddCustomer("acme");
        var phone = await _server.Phone("acme");
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.PostAsync("/api/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/messages")).StatusCode);
    }

    [Theory]
    [InlineData("""{"password":"password2"}""")]
    [InlineData("""{"isActive":false}""")]
    public async Task New_password_or_blocking_logs_out_every_phone(string change)
    {
        await _server.AddCustomer("acme");
        var phone = await _server.Phone("acme");
        var response = await _server.Admin().PutAsync("/api/admin/customers/acme",
            new StringContent(change, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("acme", "password1")).StatusCode);
    }

    [Fact]
    public async Task Unused_sessions_expire_but_used_ones_do_not()
    {
        await _server.AddCustomer("acme");
        var used = await _server.Phone("acme");
        var unused = await _server.Phone("acme");
        _server.Clock.Now += TimeSpan.FromDays(100);
        Assert.Equal(HttpStatusCode.OK, (await used.GetAsync("/api/messages")).StatusCode);
        _server.Clock.Now += TimeSpan.FromDays(100);
        Assert.Equal(HttpStatusCode.OK, (await used.GetAsync("/api/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await unused.GetAsync("/api/messages")).StatusCode);
    }
}
