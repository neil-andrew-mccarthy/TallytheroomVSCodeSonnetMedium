using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Tests;

/// <summary>Helpers that drive the API the way the web app does, and the jobs the way the worker does.</summary>
public static class Flow
{
    public static async Task<JsonElement> Json(this HttpClient client, HttpMethod method, string url, object? body = null)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = body is null ? null : JsonContent.Create(body),
        });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    public static Task<JsonElement> Get(this HttpClient c, string url) => c.Json(HttpMethod.Get, url);
    public static Task<JsonElement> Post(this HttpClient c, string url, object? body = null) => c.Json(HttpMethod.Post, url, body);
    public static Task<JsonElement> Patch(this HttpClient c, string url, object body) => c.Json(HttpMethod.Patch, url, body);
    public static Guid Id(this JsonElement e) => e.GetProperty("id").GetGuid();

    public static string Local(double daysFromNow) =>
        UkTime.ToLocal(DateTimeOffset.UtcNow.AddDays(daysFromNow)).ToString("yyyy-MM-ddTHH:mm");

    public static async Task<(Guid Id, string Path)> PublishEventAsync(
        this HttpClient client, string title = "Difficult Conversations", int capacity = 16, double days = 10,
        int pricePence = 0, object? extra = null)
    {
        var body = JsonSerializer.SerializeToNode(new
        {
            title, startLocal = Local(days), endLocal = Local(days + 0.25), venue = "Leeds", capacity, pricePence,
        })!.AsObject();
        if (extra is not null)
            foreach (var (key, value) in JsonSerializer.SerializeToNode(extra)!.AsObject().ToList())
                body[key] = value?.DeepClone();
        var id = (await client.Post("/api/events", body)).Id();
        await client.Post($"/api/events/{id}/publish");
        return (id, (await client.Get($"/api/events/{id}")).GetProperty("publicPath").GetString()!.Replace("/e/", "/api/public/"));
    }

    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient anonymous, string path, string email) =>
        anonymous.PostAsJsonAsync($"{path}/register",
            new { fields = new { email, firstName = "Pat", lastName = "Lee" }, consent = true });

    public static async Task<T> InOrgAsync<T>(this ApiFactory factory, Guid orgId, Func<IServiceProvider, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Use(orgId);
        return await work(scope.ServiceProvider);
    }

    public static Task<List<EmailSend>> EmailsAsync(this ApiFactory factory, Guid orgId, EmailType type) =>
        factory.InOrgAsync(orgId, sp => sp.GetRequiredService<AppDbContext>().EmailSends
            .Where(e => e.Type == type).OrderBy(e => e.CreatedAt).ToListAsync());

    public static async Task<Guid> OrgIdAsync(this HttpClient client) =>
        (await client.Get("/api/auth/me")).GetProperty("organisation").Id();

    public static string LinkToken(this EmailSend email, string kind) =>
        System.Text.RegularExpressions.Regex.Match(email.Html, $"/{kind}/([A-Za-z0-9_=-]+)").Groups[1].Value;

    public static MultipartFormDataContent Upload(string filename, byte[] bytes, string? mapping = null)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", filename);
        if (mapping is not null) content.Add(new StringContent(mapping), "mapping");
        return content;
    }
}
