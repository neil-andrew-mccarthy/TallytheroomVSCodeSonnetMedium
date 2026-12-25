using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TallyTheRoom.Tests;

public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Sign_up_signs_in_as_admin_of_the_new_organisation()
    {
        var (client, account) = await factory.SignUpAsync();

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal(account.Email, me.GetProperty("email").GetString());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal(account.Slug, me.GetProperty("organisation").GetProperty("slug").GetString());
    }

    [Theory]
    [InlineData("/api/auth/me")]
    [InlineData("/api/org")]
    [InlineData("/api/team")]
    public async Task Anonymous_requests_get_401(string url)
    {
        var response = await factory.NewClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_ignores_email_case_and_logout_ends_the_session()
    {
        var (_, account) = await factory.SignUpAsync();
        var client = factory.NewClient();

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = $"  {account.Email.ToUpperInvariant()} ", password = account.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        (await client.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_the_same()
    {
        var (_, account) = await factory.SignUpAsync();
        var client = factory.NewClient();

        var wrong = await client.PostAsJsonAsync("/api/auth/login", new { email = account.Email, password = "nope-nope-nope" });
        var unknown = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.test", password = "nope-nope-nope" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
    }

    [Fact]
    public async Task Taken_email_or_slug_is_rejected_with_409()
    {
        var (_, account) = await factory.SignUpAsync();
        var client = factory.NewClient();

        var sameEmail = await client.PostAsJsonAsync("/api/auth/register", account with { Slug = account.Slug + "-2" });
        var sameSlug = await client.PostAsJsonAsync("/api/auth/register", account with { Email = "other-" + account.Email });

        Assert.Equal(HttpStatusCode.Conflict, sameEmail.StatusCode);
        Assert.Contains("email", await sameEmail.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, sameSlug.StatusCode);
        Assert.Contains("slug", await sameSlug.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_sign_up_returns_field_errors()
    {
        var response = await factory.NewClient().PostAsJsonAsync("/api/auth/register",
            new { organisationName = "", slug = "Not OK!", name = "", email = "nope", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "organisationName", "slug", "name", "email", "password" })
            Assert.True(errors.TryGetProperty(field, out _), field);
    }

    [Fact]
    public async Task Writes_without_the_request_header_are_refused()
    {
        var client = factory.NewClient();
        client.DefaultRequestHeaders.Remove("X-TTR-Request");

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "a@b.test", password = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_api_routes_are_404_not_the_web_app()
    {
        var response = await factory.NewClient().GetAsync("/api/nothing-here");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
