using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public record ContactUpdate(
    string? FirstName, string? LastName, string? Email, string? Phone, string? Company, string? JobTitle,
    string? DietaryNeeds, string[]? Tags, bool? InterestedInHouse);
public record NoteBody(string? Text);
public record TagBody(Guid[]? ContactIds, string? Tag);

public static class ContactEndpoints
{
    public static IQueryable<Contact> Filter(AppDbContext db, string? q, WarmthStatus? warmth, string? tag, Guid? eventId, string? sort)
    {
        var query = db.Contacts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = $"%{q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            query = query.Where(c => EF.Functions.ILike(c.Email, like, "\\") || EF.Functions.ILike(c.Company, like, "\\")
                || EF.Functions.ILike(c.FirstName + " " + c.LastName, like, "\\"));
        }
        if (warmth is { } w) query = query.Where(c => c.WarmthStatus == w);
        if (!string.IsNullOrWhiteSpace(tag)) query = query.Where(c => c.Tags.Contains(tag));
        if (eventId is { } id)
            query = query.Where(c => db.Registrations.Any(r => r.ContactId == c.Id && r.EventId == id && r.Status != RegistrationStatus.Cancelled));
        return sort switch
        {
            "score" => query.OrderByDescending(c => c.WarmthScore).ThenBy(c => c.Email),
            "activity" => query.OrderByDescending(c => c.LastActivityAt).ThenBy(c => c.Email),
            _ => query.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ThenBy(c => c.Email),
        };
    }

    public static void MapContactEndpoints(this RouteGroupBuilder api)
    {
        const int pageSize = 50;

        api.MapGet("/contacts", async (string? q, WarmthStatus? warmth, string? tag, Guid? eventId, string? sort, int? page, AppDbContext db) =>
        {
            var query = Filter(db, q, warmth, tag, eventId, sort);
            var total = await query.CountAsync();
            var rows = await query.Skip((Math.Max(page ?? 1, 1) - 1) * pageSize).Take(pageSize)
                .Select(c => new
                {
                    c.Id, c.FirstName, c.LastName, c.Email, c.Company, c.Tags, c.WarmthScore, c.WarmthStatus, c.LastActivityAt,
                    EventsAttended = db.Registrations.Count(r => r.ContactId == c.Id && r.Status == RegistrationStatus.Attended),
                }).ToListAsync();
            var tags = await db.Database.SqlQuery<string>(
                $"SELECT DISTINCT unnest(tags) AS \"Value\" FROM contacts WHERE org_id = {db.CurrentOrg}").ToListAsync();
            return Results.Ok(new { total, pageSize, rows, tags = tags.Order() });
        });

        api.MapGet("/contacts/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var contact = await db.Contacts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id) ?? throw AppError.NotFound();
            var registrations = await db.Registrations.Where(r => r.ContactId == id).OrderByDescending(r => r.Event!.StartAt)
                .Select(r => new { r.Id, r.EventId, r.Event!.Title, r.Event.StartAt, r.Status, r.FeedbackRating, r.FeedbackComment }).ToListAsync();
            var deals = await db.Deals.Where(d => d.ContactId == id).OrderByDescending(d => d.CreatedAt)
                .Select(d => new { d.Id, d.Stage, d.ValuePence, d.SourceEventId, d.AssigneeId }).ToListAsync();
            return Results.Ok(new
            {
                contact.Id, contact.FirstName, contact.LastName, contact.Email, contact.Phone, contact.Company, contact.JobTitle,
                contact.DietaryNeeds, contact.Tags, contact.WarmthScore, contact.WarmthStatus, contact.InterestedInHouse,
                contact.GdprConsentAt, contact.UnsubscribedAt, registrations, deals,
            });
        });

        api.MapPatch("/contacts/{id:guid}", async (Guid id, ContactUpdate u, AppDbContext db, ActivityLog log, Scoring scoring) =>
        {
            var c = await db.Contacts.SingleOrDefaultAsync(x => x.Id == id) ?? throw AppError.NotFound();
            if (u.Email is not null)
            {
                var email = u.Email.Trim().ToLowerInvariant();
                if (!System.Net.Mail.MailAddress.TryCreate(email, out var p) || p.Address != email)
                    throw new AppError("Enter a valid email address.", errorField: "email");
                if (await db.Contacts.AnyAsync(x => x.Email == email && x.Id != id))
                    throw new AppError("Another contact already uses that email.", 409, "email");
                c.Email = email;
            }
            if (u.FirstName is not null) c.FirstName = Http.Optional(u.FirstName);
            if (u.LastName is not null) c.LastName = Http.Optional(u.LastName);
            if (u.Phone is not null) c.Phone = Http.Optional(u.Phone);
            if (u.Company is not null) c.Company = Http.Optional(u.Company);
            if (u.JobTitle is not null) c.JobTitle = Http.Optional(u.JobTitle);
            if (u.DietaryNeeds is not null) c.DietaryNeeds = Http.Optional(u.DietaryNeeds, 500);
            if (u.Tags is not null) c.Tags = u.Tags.Select(t => Http.Optional(t, 50)).Where(t => t.Length > 0).Distinct().ToArray();
            if (u.InterestedInHouse is { } inHouse) c.InterestedInHouse = inHouse;
            c.UpdatedAt = DateTimeOffset.UtcNow;
            log.Add("contact", "Details updated", id);
            await db.SaveChangesAsync();
            await scoring.RecalculateAsync([id]);
            return Results.NoContent();
        });

        api.MapPost("/contacts/tag", async (TagBody body, AppDbContext db, ActivityLog log) =>
        {
            var tag = Http.Required(body.Tag, "tag", "a tag", 50);
            var ids = body.ContactIds ?? [];
            var contacts = await db.Contacts.Where(c => ids.Contains(c.Id)).ToListAsync();
            foreach (var c in contacts.Where(c => !c.Tags.Contains(tag)))
            {
                c.Tags = [.. c.Tags, tag];
                log.Add("contact", $"Tagged '{tag}'", c.Id);
            }
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapGet("/contacts/{id:guid}/timeline", async (Guid id, AppDbContext db) =>
        {
            if (!await db.Contacts.AnyAsync(c => c.Id == id)) throw AppError.NotFound();
            return Results.Ok(await db.Activities.Where(a => a.ContactId == id)
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).Take(300)
                .Select(a => new
                {
                    a.Id, a.Type, a.Description, a.CreatedAt,
                    By = db.Users.Where(u => u.Id == a.UserId).Select(u => u.Name).FirstOrDefault(),
                }).ToListAsync());
        });

        api.MapPost("/contacts/{id:guid}/notes", async (Guid id, NoteBody body, AppDbContext db, ActivityLog log, Scoring scoring) =>
        {
            var c = await db.Contacts.SingleOrDefaultAsync(x => x.Id == id) ?? throw AppError.NotFound();
            log.Add("note", Http.Required(body.Text, "text", "a note", 2000), id);
            c.LastActivityAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await scoring.RecalculateAsync([id]);
            return Results.NoContent();
        });

        api.MapPost("/import/preview", (IFormFile file) =>
        {
            var sheet = ReadUpload(file);
            return Results.Ok(new
            {
                sheet.Headers, mapping = Importer.SuggestMapping(sheet.Headers), fields = Importer.Fields,
                sample = sheet.Rows.Take(5), rowCount = sheet.Rows.Count,
            });
        }).DisableAntiforgery();

        api.MapPost("/import/commit", async (HttpRequest request, Importer importer, CancellationToken ct) =>
        {
            var form = await request.ReadFormAsync(ct);
            var file = form.Files["file"] ?? throw new AppError("Choose a file.", errorField: "file");
            Dictionary<string, int> mapping;
            try { mapping = Json.Read(form["mapping"].ToString(), new Dictionary<string, int>()); }
            catch (System.Text.Json.JsonException) { throw new AppError("The column mapping is not valid."); }
            return Results.Ok(await importer.CommitAsync(ReadUpload(file), mapping, Http.Optional(Path.GetFileName(file.FileName)), ct));
        });
    }

    private static Sheet ReadUpload(IFormFile file)
    {
        if (file.Length > 5_000_000) throw new AppError("Choose a file up to 5 MB.", errorField: "file");
        using var stream = file.OpenReadStream();
        return Importer.Read(stream, file.FileName);
    }
}
