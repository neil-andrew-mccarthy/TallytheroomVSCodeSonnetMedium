using System.Net.Mail;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public record OrgUpdate(string? Name, string? Slug, string? BrandColour, string? SenderName, string? LogoUrl);
public record Invite(string? Email, string? Name, string? Role);
public record EmailWording(string? Type, string? Subject, string? Body);

public static partial class SettingsEndpoints
{
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Colour();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    public static void MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/org", async (AppDbContext db) =>
            await db.Organisations
                .Select(o => new { o.Id, o.Name, o.Slug, o.BrandColour, o.LogoUrl, o.SenderName, o.Timezone })
                .SingleOrDefaultAsync() is { } org ? Results.Ok(org) : Results.NotFound());

        api.MapPatch("/org", async (OrgUpdate u, AppDbContext db, ClaimsPrincipal me) =>
        {
            var org = await db.Organisations.SingleAsync();
            if (u.Name is not null) org.Name = Http.Required(u.Name, "name", "a name", 120);
            if (u.SenderName is not null) org.SenderName = Http.Required(u.SenderName, "senderName", "a sender name", 120);
            if (u.BrandColour is not null)
                org.BrandColour = Colour().IsMatch(u.BrandColour) ? u.BrandColour
                    : throw new AppError("Use a colour such as #1D4ED8.", errorField: "brandColour");
            if (u.LogoUrl is not null)
                org.LogoUrl = u.LogoUrl.Length == 0 ? null : OwnFile(u.LogoUrl, org.Id);
            if (u.Slug is not null && u.Slug != org.Slug)
            {
                var slug = u.Slug.Trim().ToLowerInvariant();
                if (slug.Length is < 3 or > 50 || !SlugPattern().IsMatch(slug))
                    throw new AppError("Use 3 to 50 lower-case letters, numbers and single hyphens.", errorField: "slug");
                if (await db.Organisations.IgnoreQueryFilters().AnyAsync(o => o.Slug == slug && o.Id != org.Id))
                    throw new AppError("That web address is taken.", 409, "slug");
                org.Slug = slug;
            }
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization("admin");

        api.MapGet("/team", async (AppDbContext db) =>
            await db.Users.OrderBy(u => u.Name)
                .Select(u => new { u.Id, u.Name, u.Email, Role = u.Role.ToString().ToLower() }).ToListAsync());

        api.MapPost("/team/invite", async (Invite i, AppDbContext db, Emails emails, ActivityLog log) =>
        {
            var email = i.Email?.Trim().ToLowerInvariant() ?? "";
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                throw new AppError("Enter a valid email address.", errorField: "email");
            var name = Http.Required(i.Name, "name", "their name", 120);
            var role = i.Role == "admin" ? UserRole.Admin : UserRole.Staff;
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email))
                throw new AppError("That person already has an account.", 409, "email");
            var org = await db.Organisations.SingleAsync();
            var token = Tokens.New();
            db.AccessTokens.Add(new AccessToken
            {
                Email = email, Name = name, Role = role, TokenHash = Tokens.Hash(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            });
            var link = $"{emails.PublicUrl}/invite/{token}";
            emails.QueueSystem(EmailType.TeamInvite, email, $"Join {org.Name} on TallyTheRoom",
                $"Hi {name},\n\nYou have been invited to {org.Name}. Set your password within 7 days: {link}");
            log.Add("team", $"Invited {name} to the team");
            await db.SaveChangesAsync();
            return Results.Ok(new { link });
        }).RequireAuthorization("admin");

        api.MapGet("/email-templates", async (Guid? eventId, AppDbContext db, Emails emails) =>
        {
            if (eventId is { } id && !await db.Events.AnyAsync(e => e.Id == id)) throw AppError.NotFound();
            var result = new List<object>();
            foreach (var type in Emails.Defaults.Keys)
            {
                var (subject, body) = type == EmailType.Invite
                    ? Emails.Defaults[type]
                    : await emails.TemplateAsync(type, eventId);
                result.Add(new { Type = type, Subject = subject, Body = body });
            }
            return Results.Ok(result);
        });

        api.MapPut("/email-templates", async (EmailWording w, AppDbContext db) =>
        {
            await SaveWordingAsync(db, null, w);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization("admin");
    }

    public static async Task SaveWordingAsync(AppDbContext db, Guid? eventId, EmailWording w)
    {
        if (!Enum.TryParse<EmailType>(w.Type, true, out var type) || !Emails.Defaults.ContainsKey(type)
            || type == EmailType.Invite)
            throw new AppError("Unknown email type.");
        var subject = Http.Required(w.Subject, "subject", "a subject", 200);
        var body = Http.Required(w.Body, "body", "the message", 5000);
        var existing = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Type == type && t.EventId == eventId);
        if (existing is null) db.EmailTemplates.Add(new EmailTemplate { Type = type, EventId = eventId, Subject = subject, Body = body });
        else (existing.Subject, existing.Body) = (subject, body);
    }

    /// <summary>Images must be ones this organisation uploaded, never an arbitrary address.</summary>
    public static string OwnFile(string url, Guid orgId) =>
        url.StartsWith($"/files/{orgId:N}/", StringComparison.Ordinal) && !url.Contains("..")
            ? url : throw new AppError("Upload the image first.");

    public static void MapUploadEndpoints(this WebApplication app, RouteGroupBuilder api)
    {
        api.MapPost("/uploads", async (IFormFile file, IFileStore store, ITenantContext tenant, CancellationToken ct) =>
        {
            if (file.Length is 0 or > 2_000_000) throw new AppError("Choose an image up to 2 MB.", errorField: "file");
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            // Judged by content, not filename. SVG is refused because it can carry script.
            var (ext, type) = bytes switch
            {
                [0x89, 0x50, 0x4E, 0x47, ..] => ("png", "image/png"),
                [0xFF, 0xD8, 0xFF, ..] => ("jpg", "image/jpeg"),
                [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => ("webp", "image/webp"),
                _ => throw new AppError("Use a PNG, JPEG or WebP image.", errorField: "file"),
            };
            var key = $"{tenant.OrgId:N}/{Guid.NewGuid():N}.{ext}";
            await store.SaveAsync(key, bytes, type, ct);
            return Results.Ok(new { url = $"/files/{key}" });
        }).DisableAntiforgery();

        app.MapGet("/files/{org:guid}/{name}", async (Guid org, string name, IFileStore store, HttpContext http, CancellationToken ct) =>
        {
            var parts = name.Split('.');
            if (parts.Length != 2 || !Guid.TryParse(parts[0], out var id) || parts[1] is not ("png" or "jpg" or "webp"))
                return Results.NotFound();
            var stream = await store.OpenAsync($"{org:N}/{id:N}.{parts[1]}", ct);
            if (stream is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Stream(stream, parts[1] == "jpg" ? "image/jpeg" : $"image/{parts[1]}");
        });
    }
}
