using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public record PublicRegistration(Dictionary<string, string>? Fields, Dictionary<string, string>? Answers, bool Consent);
public record Feedback(int Rating, string? Comment);

/// <summary>No sign-in. Each request finds its organisation first, then sets the tenant so the usual filters apply.</summary>
public static class PublicEndpoints
{
    private static async Task<(Organisation Org, Event Event)> PageAsync(string orgSlug, string eventSlug, AppDbContext db, ITenantContext tenant)
    {
        var org = await db.Organisations.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(o => o.Slug == orgSlug)
                  ?? throw AppError.NotFound();
        tenant.Use(org.Id);
        var ev = await db.Events.AsNoTracking().SingleOrDefaultAsync(e => e.Slug == eventSlug && e.Status != EventStatus.Draft)
                 ?? throw AppError.NotFound();
        return (org, ev);
    }

    private static async Task<(Organisation Org, Registration Reg)> LinkAsync(string token, AppDbContext db, ITenantContext tenant)
    {
        var orgId = await db.Registrations.IgnoreQueryFilters().Where(r => r.CancelToken == token)
            .Select(r => (Guid?)r.OrgId).SingleOrDefaultAsync() ?? throw AppError.NotFound();
        tenant.Use(orgId);
        var reg = await db.Registrations.AsNoTracking().Include(r => r.Event).Include(r => r.Contact)
            .SingleAsync(r => r.CancelToken == token);
        return (await db.Organisations.AsNoTracking().SingleAsync(), reg);
    }

    private static object Brand(Organisation o) => new { o.Name, o.BrandColour, o.LogoUrl };

    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/public").RequireRateLimiting("public");

        api.MapGet("/{org}/{ev}", async (string org, string ev, AppDbContext db, ITenantContext tenant, Registrations registrations) =>
        {
            var (o, e) = await PageAsync(org, ev, db, tenant);
            var left = Math.Max(0, e.Capacity - await registrations.SeatsTakenAsync(e.Id));
            return Results.Ok(new
            {
                organisation = Brand(o), e.Title, e.Venue, e.Capacity, e.PricePence, placesLeft = left,
                date = UkTime.Date(e.StartAt), start = UkTime.Time(e.StartAt), end = UkTime.Time(e.EndAt),
                open = e.Status == EventStatus.Published && e.EndAt > DateTimeOffset.UtcNow,
                hero = Json.Read(e.HeroJson, new Hero(null, null, null)),
                blocks = Json.Read(e.BlocksJson, new List<Block>()),
                form = Json.Form(e.FormFieldsJson),
            });
        });

        api.MapPost("/{org}/{ev}/register", async (string org, string ev, PublicRegistration body, AppDbContext db,
            ITenantContext tenant, Registrations registrations) =>
        {
            var (_, e) = await PageAsync(org, ev, db, tenant);
            var form = Json.Form(e.FormFieldsJson);
            var fields = body.Fields ?? [];
            var email = fields.GetValueOrDefault("email")?.Trim().ToLowerInvariant() ?? "";
            if (email.Length > 254 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                throw new AppError("Enter a valid email address.", errorField: "email");
            if (!body.Consent) throw new AppError("Tick the consent box to register.", errorField: "consent");

            string Field(string key, string label)
            {
                if (!form.Fields.TryGetValue(key, out var setting) || !setting.Enabled) return "";
                var value = Http.Optional(fields.GetValueOrDefault(key), key == "dietaryNeeds" ? 500 : 200);
                if (setting.Required && value.Length == 0) throw new AppError($"Enter your {label.ToLowerInvariant()}.", errorField: key);
                return value;
            }
            var labels = FormConfig.Predefined.ToDictionary(p => p.Key, p => p.Label);
            var attendee = new Attendee(email, Field("firstName", labels["firstName"]), Field("lastName", labels["lastName"]),
                Field("phone", labels["phone"]), Field("company", labels["company"]), Field("jobTitle", labels["jobTitle"]),
                Field("dietaryNeeds", labels["dietaryNeeds"]));

            var answers = new Dictionary<string, string>();
            foreach (var q in form.Questions)
            {
                var value = Http.Optional(body.Answers?.GetValueOrDefault(q.Id), 1000);
                if (q.Type == "checkbox") value = value is "Yes" or "true" ? "Yes" : "";
                if (q.Type == "dropdown" && value.Length > 0 && q.Options?.Contains(value) != true)
                    throw new AppError($"Choose one of the options for '{q.Label}'.", errorField: q.Id);
                if (q.Required && value.Length == 0) throw new AppError($"Answer '{q.Label}'.", errorField: q.Id);
                if (value.Length > 0) answers[q.Id] = value;
            }
            var reg = await registrations.RegisterAsync(e.Id, attendee, answers, RegistrationSource.Public, consent: true);
            return Results.Ok(new { waitlisted = reg.Status == RegistrationStatus.Waitlisted });
        });

        // Links act only on POST, so mail scanners that follow them change nothing.
        api.MapGet("/link/{token}", async (string token, AppDbContext db, ITenantContext tenant, Jobs jobs) =>
        {
            var (org, reg) = await LinkAsync(token, db, tenant);
            var e = reg.Event!;
            var next = await jobs.NextDateAsync(e, DateTimeOffset.UtcNow);
            return Results.Ok(new
            {
                organisation = Brand(org), e.Title, date = UkTime.Date(e.StartAt), start = UkTime.Time(e.StartAt), e.Venue,
                reg.Status, reg.Contact!.FirstName,
                offerOpen = reg.Status == RegistrationStatus.Waitlisted && reg.OfferExpiresAt > DateTimeOffset.UtcNow,
                next = next is null ? null : new { next.Title, date = UkTime.Date(next.StartAt), start = UkTime.Time(next.StartAt), next.Venue },
                feedbackGiven = reg.FeedbackRating != null,
            });
        });

        api.MapPost("/cancel/{token}", async (string token, AppDbContext db, ITenantContext tenant, Registrations registrations) =>
        {
            var (_, reg) = await LinkAsync(token, db, tenant);
            await registrations.CancelAsync(reg.Id);
            return Results.NoContent();
        });

        api.MapPost("/claim/{token}", async (string token, AppDbContext db, ITenantContext tenant, Registrations registrations) =>
        {
            var (_, reg) = await LinkAsync(token, db, tenant);
            await registrations.ClaimAsync(reg.Id);
            return Results.NoContent();
        });

        api.MapPost("/rebook/{token}", async (string token, AppDbContext db, ITenantContext tenant, Registrations registrations, Jobs jobs) =>
        {
            var (_, reg) = await LinkAsync(token, db, tenant);
            if (reg.Status != RegistrationStatus.NoShow) throw new AppError("This link is not needed any more.", 409);
            var next = await jobs.NextDateAsync(reg.Event!, DateTimeOffset.UtcNow)
                       ?? throw new AppError("There is no later date to book yet.", 409);
            var booked = await registrations.RegisterAsync(next.Id, new Attendee(reg.Contact!.Email),
                Json.Answers(reg.AnswersJson), RegistrationSource.Public, consent: false);
            return Results.Ok(new { waitlisted = booked.Status == RegistrationStatus.Waitlisted });
        });

        api.MapPost("/feedback/{token}", async (string token, Feedback body, AppDbContext db, ITenantContext tenant, ActivityLog log) =>
        {
            var (_, found) = await LinkAsync(token, db, tenant);
            if (body.Rating is < 1 or > 5) throw new AppError("Choose a rating from 1 to 5.", errorField: "rating");
            var reg = await db.Registrations.SingleAsync(r => r.Id == found.Id);
            if (reg.Status != RegistrationStatus.Attended) throw new AppError("Feedback is for people who attended.", 409);
            reg.FeedbackRating = body.Rating;
            reg.FeedbackComment = Http.Optional(body.Comment, 2000);
            log.Add("feedback", $"Feedback: {body.Rating}/5", reg.ContactId, reg.EventId);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPost("/unsubscribe/{token}", async (string token, AppDbContext db, ITenantContext tenant, ActivityLog log) =>
        {
            var orgId = await db.Contacts.IgnoreQueryFilters().Where(c => c.UnsubscribeToken == token)
                .Select(c => (Guid?)c.OrgId).SingleOrDefaultAsync() ?? throw AppError.NotFound();
            tenant.Use(orgId);
            var contact = await db.Contacts.SingleAsync(c => c.UnsubscribeToken == token);
            if (contact.UnsubscribedAt is null)
            {
                contact.UnsubscribedAt = DateTimeOffset.UtcNow;
                log.Add("unsubscribe", "Unsubscribed from invitations and follow-ups", contact.Id);
                await db.SaveChangesAsync();
            }
            return Results.NoContent();
        });

        app.MapPost("/api/webhooks/resend", ResendWebhook);
    }

    /// <summary>Resend signs webhooks in the Svix format.</summary>
    public static bool ValidSignature(string secret, string id, string timestamp, string body, string signatures, DateTimeOffset now)
    {
        if (!long.TryParse(timestamp, out var seconds) || Math.Abs(now.ToUnixTimeSeconds() - seconds) > 300) return false;
        var key = Convert.FromBase64String(secret.StartsWith("whsec_") ? secret[6..] : secret);
        var expected = Encoding.ASCII.GetBytes("v1," + Convert.ToBase64String(
            HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}"))));
        return signatures.Split(' ').Any(s => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(s), expected));
    }

    private static async Task<IResult> ResendWebhook(
        HttpRequest request, IConfiguration config, AppDbContext db, ITenantContext tenant, ActivityLog log, Scoring scoring)
    {
        var secret = config["Email:ResendWebhookSecret"];
        if (string.IsNullOrEmpty(secret)) return Results.NotFound();
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        if (!ValidSignature(secret, request.Headers["svix-id"].ToString(), request.Headers["svix-timestamp"].ToString(),
                body, request.Headers["svix-signature"].ToString(), DateTimeOffset.UtcNow))
            return Results.Unauthorized();

        using var json = JsonDocument.Parse(body);
        var type = json.RootElement.GetProperty("type").GetString();
        if (type is not ("email.opened" or "email.clicked")) return Results.Ok();
        var providerId = json.RootElement.GetProperty("data").GetProperty("email_id").GetString();
        var found = await db.EmailSends.IgnoreQueryFilters().Where(e => e.ProviderId == providerId)
            .Select(e => new { e.Id, e.OrgId }).FirstOrDefaultAsync();
        if (found is null) return Results.Ok();
        tenant.Use(found.OrgId);
        var email = await db.EmailSends.SingleAsync(e => e.Id == found.Id);

        var now = DateTimeOffset.UtcNow;
        var clicked = type == "email.clicked";
        if (clicked ? email.ClickedAt != null : email.OpenedAt != null) return Results.Ok(); // repeats do not add points
        email.OpenedAt ??= now;
        if (clicked) email.ClickedAt = now;
        if (email.ContactId is { } contactId)
        {
            var contact = await db.Contacts.SingleAsync(c => c.Id == contactId);
            contact.LastActivityAt = now;
            log.Add(clicked ? "email_clicked" : "email_opened",
                $"{(clicked ? "Clicked a link in" : "Opened")}: {email.Subject}", contactId, email.EventId);
            await db.SaveChangesAsync();
            var opens = await db.EmailSends.Where(e => e.ContactId == contactId && e.OpenedAt != null)
                .Select(e => e.OpenedAt!.Value).ToListAsync();
            contact.BestSendHour = opens.GroupBy(o => UkTime.ToLocal(o).Hour)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max()).First().Key;
            await db.SaveChangesAsync();
            await scoring.RecalculateAsync([contactId]);
        }
        else await db.SaveChangesAsync();
        return Results.Ok();
    }
}
