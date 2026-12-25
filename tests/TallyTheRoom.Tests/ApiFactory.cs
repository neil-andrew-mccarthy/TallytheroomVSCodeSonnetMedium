using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace TallyTheRoom.Tests;

/// <summary>Runs the real API against a throwaway PostgreSQL container.</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    Task IAsyncLifetime.DisposeAsync() => _postgres.DisposeAsync().AsTask();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("RateLimits:AuthPerMinute", "1000");
        builder.UseSetting("RateLimits:PublicPerMinute", "1000");
    }

    public HttpClient NewClient()
    {
        var client = CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-TTR-Request", "1");
        return client;
    }

    public async Task<(HttpClient Client, Account Account)> SignUpAsync()
    {
        var id = Guid.NewGuid().ToString("N")[..10];
        var account = new Account($"Org {id}", $"org-{id}", "Sam Admin", $"sam-{id}@example.test", "correct-horse-battery");
        var client = NewClient();
        (await client.PostAsJsonAsync("/api/auth/register", account)).EnsureSuccessStatusCode();
        return (client, account);
    }
}

public record Account(string OrganisationName, string Slug, string Name, string Email, string Password);
