using System.Net.Mail;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public record EventBody(
    string? Title, DateTime? StartLocal, DateTime? EndLocal, string? Venue, int? Capacity, int? PricePence,
    Hero? Hero, List<Block>? Blocks, FormConfig? Form, bool? NoShowRecovery, List<EmailWording>? Emails);
public record CostBody(string? Label, int? AmountPence);
public record AttendeeBody(string? Email, string? FirstName, string? LastName, string? Phone, string? Company,
    string? JobTitle, string? DietaryNeeds, Dictionary<string, string>? Answers);
public record RegistrationUpdate(RegistrationStatus? Status, bool? Paid, Guid? EventId, Dictionary<string, string>? Answers);
public record TemplateBody(Guid EventId, string? Name);
public record FromTemplate(DateTime? StartLocal, string? Venue);

/// <summary>Everything a repeat course needs, apart from date and venue.</summary>
public record Snapshot(
    string Title, string Venue, int DurationMinutes, int Capacity, int PricePence, string HeroJson, string BlocksJson,
    string FormFieldsJson, bool NoShowRecovery, List<SnapshotCost> Costs, List<SnapshotEmail> Emails);
public record SnapshotCost(string Label, int AmountPence);
public record SnapshotEmail(EmailType Type, string Subject, string Body);

public static partial class EventEndpoints
{
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlug();

    private static async Task<string> UniqueSlugAsync(AppDbContext db, string title, DateTimeOffset start)
    {
        var stem = NonSlug().Replace(title.ToLowerInvariant(), "-").Trim('-');
        stem = stem.Length == 0 ? "event" : stem[..Math.Min(stem.Length, 60)].TrimEnd('-');
        var slug = stem;
        if (await db.Events.AnyAsync(e => e.Slug == slug)) slug = $"{stem}-{UkTime.ToLocal(start):yyyy-MM-dd}";
        for (var i = 2; await db.Events.AnyAsync(e => e.Slug == slug); i++)
            slug = $"{stem}-{UkTime.ToLocal(start):yyyy-MM-dd}-{i}";
        return slug;
    }

    private static async Task<Event> FindAsync(AppDbContext db, Guid id) =>
        await db.Events.SingleOrDefaultAsync(e => e.Id == id) ?? throw AppError.NotFound();

    private static async Task ApplyAsync(AppDbContext db, Event ev, EventBody b)
    {
        if (b.Title is not null) ev.Title = Http.Required(b.Title, "title", "a title", 150);
        if (b.StartLocal is { } start) ev.StartAt = UkTime.FromLocal(start);
        if (b.EndLocal is { } end) ev.EndAt = UkTime.FromLocal(end);
        if (ev.EndAt <= ev.StartAt) throw new AppError("The end must be after the start.", errorField: "endLocal");
        if (b.Venue is not null) ev.Venue = Http.Optional(b.Venue);
        if (b.Capacity is { } capacity) ev.Capacity = capacity is > 0 and <= 10_000 ? capacity
            : throw new AppError("Set a capacity between 1 and 10,000.", errorField: "capacity");
        if (b.PricePence is { } price) ev.PricePence = price is >= 0 and <= 10_000_000 ? price
            : throw new AppError("Enter a price of £0 to £100,000.", errorField: "pricePence");
        if (b.Hero is { } hero)
        {
            if (!string.IsNullOrEmpty(hero.ImageUrl)) SettingsEndpoints.OwnFile(hero.ImageUrl, ev.OrgId == Guid.Empty ? db.CurrentOrg!.Value : ev.OrgId);
            ev.HeroJson = Json.Write(new Hero(hero.ImageUrl, Http.Optional(hero.Headline, 150), Http.Optional(hero.Subheadline, 300)));
        }
        if (b.Blocks is { } blocks)
        {
            if (blocks.Count > 30) throw new AppError("Use up to 30 blocks.");
            ev.BlocksJson = Json.Write(blocks
                .Where(x => x.Type is "description" or "agenda" or "trainer" or "location" or "faq")
                .Select(x => new Block(x.Type, Http.Optional(x.Title, 150), Http.Optional(x.Text, 5000))).ToList());
        }
        if (b.Form is { Fields: not null, Questions: not null } form)
        {
            if (form.Questions.Count > 30) throw new AppError("Use up to 30 questions.");
            var questions = form.Questions.Select(q => new Question(
                string.IsNullOrWhiteSpace(q.Id) ? Guid.NewGuid().ToString("N")[..8] : Http.Optional(q.Id, 40),
                Http.Required(q.Label, "questions", "a label for every question", 200),
                q.Type is "dropdown" or "checkbox" ? q.Type : "text",
                q.Type == "dropdown" ? (q.Options ?? []).Select(o => Http.Optional(o, 100)).Where(o => o.Length > 0).ToList() : null,
                q.Required, q.InHouseInterest)).ToList();
            if (questions.Any(q => q.Type == "dropdown" && q.Options!.Count == 0))
                throw new AppError("Give every dropdown at least one option.", errorField: "questions");
            var fields = FormConfig.Predefined.Where(p => form.Fields.TryGetValue(p.Key, out var f) && f.Enabled)
                .ToDictionary(p => p.Key, p => form.Fields[p.Key]);
            ev.FormFieldsJson = Json.Write(new FormConfig(fields, questions));
        }
        if (b.NoShowRecovery is { } recovery) ev.NoShowRecovery = recovery;
    }

    private static async Task<Snapshot> SnapshotAsync(AppDbContext db, Event ev) => new(
        ev.Title, ev.Venue, (int)(ev.EndAt - ev.StartAt).TotalMinutes, ev.Capacity, ev.PricePence, ev.HeroJson,
        ev.BlocksJson, ev.FormFieldsJson, ev.NoShowRecovery,
        await db.EventCosts.Where(c => c.EventId == ev.Id).Select(c => new SnapshotCost(c.Label, c.AmountPence)).ToListAsync(),
        await db.EmailTemplates.Where(t => t.EventId == ev.Id).Select(t => new SnapshotEmail(t.Type, t.Subject, t.Body)).ToListAsync());

    private static async Task<Event> CreateFromAsync(
        AppDbContext db, Snapshot s, Guid? templateId, DateTimeOffset start, string venue, Guid userId)
    {
        var ev = new Event
        {
            TemplateId = templateId, Title = s.Title, Slug = await UniqueSlugAsync(db, s.Title, start),
            StartAt = start, EndAt = start.AddMinutes(s.DurationMinutes), Venue = venue, Capacity = s.Capacity,
            PricePence = s.PricePence, HeroJson = s.HeroJson, BlocksJson = s.BlocksJson,
            FormFieldsJson = s.FormFieldsJson, NoShowRecovery = s.NoShowRecovery, CreatedBy = userId,
        };
        db.Events.Add(ev);
        foreach (var c in s.Costs) db.EventCosts.Add(new EventCost { EventId = ev.Id, Label = c.Label, AmountPence = c.AmountPence });
        foreach (var e in s.Emails) db.EmailTemplates.Add(new EmailTemplate { EventId = ev.Id, Type = e.Type, Subject = e.Subject, Body = e.Body });
        return ev;
    }

    public static async Task<List<object>> AttendeesAsync(AppDbContext db, Guid eventId, string? status)
    {
        var query = db.Registrations.AsNoTracking().Include(r => r.Contact).Where(r => r.EventId == eventId);
        if (Enum.TryParse<RegistrationStatus>(status, true, out var s)) query = query.Where(r => r.Status == s);
        return (await query.OrderBy(r => r.CreatedAt).ToListAsync()).Select(r => (object)new
        {
            r.Id, r.ContactId, r.Contact!.FirstName, r.Contact.LastName, r.Contact.Email, r.Contact.Phone, r.Contact.Company,
            r.Contact.JobTitle, r.Contact.DietaryNeeds, r.Contact.WarmthStatus, r.Status, r.Paid, r.Source, r.CreatedAt,
            r.OfferExpiresAt, Answers = Json.Answers(r.AnswersJson),
        }).ToList();
    }

    public static void MapEventEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/events", async (AppDbContext db, Reports reports) =>
        {
            var events = await db.Events.AsNoTracking().OrderByDescending(e => e.StartAt).ToListAsync();
            var roi = (await reports.RoiAsync(events)).ToDictionary(r => r.EventId);
            return events.Select(e => new
            {
                e.Id, e.Title, e.Slug, e.StartAt, e.EndAt, e.Venue, e.Capacity, e.Status,
                roi[e.Id].Registered, RevenuePence = roi[e.Id].TicketRevenuePence,
            });
        });

        api.MapPost("/events", async (EventBody body, AppDbContext db, ActivityLog log, ClaimsPrincipal me) =>
        {
            var title = Http.Required(body.Title, "title", "a title", 150);
            if (body.StartLocal is null) throw new AppError("Choose a start date and time.", errorField: "startLocal");
            var start = UkTime.FromLocal(body.StartLocal.Value);
            var ev = new Event
            {
                Title = title, Slug = await UniqueSlugAsync(db, title, start), StartAt = start, EndAt = start.AddHours(1),
                Capacity = 16, CreatedBy = me.UserId(), FormFieldsJson = Json.Write(FormConfig.Default),
            };
            await ApplyAsync(db, ev, body);
            db.Events.Add(ev);
            foreach (var wording in body.Emails ?? []) await SettingsEndpoints.SaveWordingAsync(db, ev.Id, wording);
            log.Add("event", $"Created {ev.Title}", eventId: ev.Id);
            await db.SaveChangesAsync();
            return Results.Created($"/api/events/{ev.Id}", new { ev.Id });
        });

        api.MapGet("/events/{id:guid}", async (Guid id, AppDbContext db, Registrations registrations) =>
        {
            var ev = await FindAsync(db, id);
            var org = await db.Organisations.SingleAsync();
            var counts = await db.Registrations.Where(r => r.EventId == id).GroupBy(r => r.Status)
                .Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
            return Results.Ok(new
            {
                ev.Id, ev.Title, ev.Slug, ev.Status, ev.Venue, ev.Capacity, ev.PricePence, ev.NoShowRecovery, ev.TemplateId,
                StartLocal = UkTime.ToLocal(ev.StartAt).ToString("yyyy-MM-ddTHH:mm"),
                EndLocal = UkTime.ToLocal(ev.EndAt).ToString("yyyy-MM-ddTHH:mm"),
                ev.StartAt, ev.EndAt,
                Hero = Json.Read(ev.HeroJson, new Hero(null, null, null)),
                Blocks = Json.Read(ev.BlocksJson, new List<Block>()),
                Form = Json.Form(ev.FormFieldsJson),
                PublicPath = $"/e/{org.Slug}/{ev.Slug}",
                SeatsTaken = await registrations.SeatsTakenAsync(id),
                Counts = counts.ToDictionary(c => c.Key.ToString(), c => c.Count),
            });
        });

        api.MapPatch("/events/{id:guid}", async (Guid id, EventBody body, AppDbContext db, Registrations registrations, ActivityLog log) =>
        {
            await FindAsync(db, id);
            await registrations.LockedAsync(id, async (ev, org) =>
            {
                await ApplyAsync(db, ev, body);
                if (ev.Capacity < await registrations.SeatsTakenAsync(id))
                    throw new AppError("Capacity cannot be lower than the places already taken.", 409, "capacity");
                foreach (var wording in body.Emails ?? []) await SettingsEndpoints.SaveWordingAsync(db, id, wording);
                log.Add("event", $"Updated {ev.Title}", eventId: id);
                await registrations.FillSpacesAsync(ev, org);
                return true;
            });
            return Results.NoContent();
        });

        api.MapPost("/events/{id:guid}/publish", async (Guid id, AppDbContext db, ActivityLog log) =>
        {
            var ev = await FindAsync(db, id);
            if (ev.EndAt <= DateTimeOffset.UtcNow) throw new AppError("This event's date has passed.", 409);
            ev.Status = EventStatus.Published;
            log.Add("event", $"Published {ev.Title}", eventId: id);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPost("/events/{id:guid}/close", async (Guid id, AppDbContext db, ActivityLog log) =>
        {
            var ev = await FindAsync(db, id);
            if (ev.Status == EventStatus.Draft) throw new AppError("Publish the event before closing it.", 409);
            if (ev.StartAt > DateTimeOffset.UtcNow) throw new AppError("The event has not started yet.", 409);
            if (ev.Status != EventStatus.Closed)
            {
                ev.Status = EventStatus.Closed;
                log.Add("event", $"Closed {ev.Title}", eventId: id);
                await db.SaveChangesAsync();
            }
            var handoff = await db.Registrations
                .Where(r => r.EventId == id && r.Status == RegistrationStatus.Attended && r.Contact!.WarmthStatus != WarmthStatus.Cold
                            && !db.Deals.Any(d => d.ContactId == r.ContactId && d.SourceEventId == id))
                .OrderByDescending(r => r.Contact!.WarmthScore)
                .Select(r => new
                {
                    r.ContactId, r.Contact!.FirstName, r.Contact.LastName, r.Contact.Email, r.Contact.Company,
                    r.Contact.WarmthScore, r.Contact.WarmthStatus,
                }).ToListAsync();
            var unmarked = await db.Registrations.CountAsync(r => r.EventId == id && r.Status == RegistrationStatus.Registered);
            return Results.Ok(new { contacts = handoff, unmarked, thankYouSent = ev.ThankYouSentAt != null });
        });

        api.MapPost("/events/{id:guid}/duplicate", async (Guid id, FromTemplate body, AppDbContext db, ActivityLog log, ClaimsPrincipal me) =>
        {
            var source = await FindAsync(db, id);
            var start = body.StartLocal is { } s ? UkTime.FromLocal(s) : source.StartAt.AddDays(7);
            var copy = await CreateFromAsync(db, await SnapshotAsync(db, source), source.TemplateId, start,
                body.Venue ?? source.Venue, me.UserId());
            log.Add("event", $"Duplicated {source.Title}", eventId: copy.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { copy.Id });
        });

        api.MapGet("/events/{id:guid}/roi", async (Guid id, AppDbContext db, Reports reports) =>
        {
            var ev = await FindAsync(db, id);
            var costs = await db.EventCosts.Where(c => c.EventId == id).OrderBy(c => c.CreatedAt)
                .Select(c => new { c.Id, c.Label, c.AmountPence }).ToListAsync();
            return Results.Ok(new { roi = (await reports.RoiAsync([ev]))[0], costs });
        });

        api.MapPost("/events/{id:guid}/costs", async (Guid id, CostBody body, AppDbContext db, ActivityLog log) =>
        {
            var ev = await FindAsync(db, id);
            var amount = body.AmountPence is >= 0 and <= 100_000_000 ? body.AmountPence.Value
                : throw new AppError("Enter an amount of £0 or more.", errorField: "amountPence");
            db.EventCosts.Add(new EventCost { EventId = id, Label = Http.Required(body.Label, "label", "a label", 100), AmountPence = amount });
            log.Add("cost", $"Added a cost to {ev.Title}", eventId: id);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapDelete("/costs/{id:guid}", async (Guid id, AppDbContext db, ActivityLog log) =>
        {
            var cost = await db.EventCosts.SingleOrDefaultAsync(c => c.Id == id) ?? throw AppError.NotFound();
            db.EventCosts.Remove(cost);
            log.Add("cost", $"Removed the cost '{cost.Label}'", eventId: cost.EventId);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapGet("/events/{id:guid}/registrations", async (Guid id, string? status, AppDbContext db) =>
        {
            var ev = await FindAsync(db, id);
            return Results.Ok(new { rows = await AttendeesAsync(db, id, status), questions = Json.Form(ev.FormFieldsJson).Questions });
        });

        api.MapPost("/events/{id:guid}/registrations", async (Guid id, AttendeeBody b, AppDbContext db, Registrations registrations) =>
        {
            await FindAsync(db, id);
            var email = b.Email?.Trim().ToLowerInvariant() ?? "";
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                throw new AppError("Enter a valid email address.", errorField: "email");
            var reg = await registrations.RegisterAsync(id,
                new Attendee(email, Http.Optional(b.FirstName), Http.Optional(b.LastName), Http.Optional(b.Phone),
                    Http.Optional(b.Company), Http.Optional(b.JobTitle), Http.Optional(b.DietaryNeeds, 500)),
                b.Answers ?? [], RegistrationSource.Manual, consent: false);
            return Results.Ok(new { reg.Id, reg.Status });
        });

        api.MapPatch("/registrations/{id:guid}", async (Guid id, RegistrationUpdate u, AppDbContext db, Registrations registrations, ActivityLog log) =>
        {
            var reg = await db.Registrations.SingleOrDefaultAsync(r => r.Id == id) ?? throw AppError.NotFound();
            if (u.Paid is { } paid && paid != reg.Paid)
            {
                reg.Paid = paid;
                log.Add("payment", paid ? "Marked as paid" : "Marked as unpaid", reg.ContactId, reg.EventId);
            }
            if (u.Answers is not null) reg.AnswersJson = Json.Write(u.Answers);
            await db.SaveChangesAsync();
            if (u.EventId is { } target)
            {
                await FindAsync(db, target);
                await registrations.MoveAsync(id, target);
            }
            else if (u.Status is { } status) await registrations.SetStatusAsync(id, status);
            return Results.NoContent();
        });

        api.MapDelete("/registrations/{id:guid}", async (Guid id, Registrations registrations) =>
        {
            await registrations.RemoveAsync(id);
            return Results.NoContent();
        });

        api.MapGet("/templates", async (AppDbContext db) =>
            (await db.Templates.AsNoTracking().OrderBy(t => t.Name).ToListAsync()).Select(t =>
            {
                var s = Json.Read<Snapshot>(t.SnapshotJson, null!);
                return new { t.Id, t.Name, s.Title, s.Venue, s.Capacity, s.PricePence, t.CreatedAt };
            }));

        api.MapPost("/templates", async (TemplateBody body, AppDbContext db, ActivityLog log) =>
        {
            var ev = await FindAsync(db, body.EventId);
            var template = new Template
            {
                Name = Http.Required(body.Name ?? ev.Title, "name", "a name", 150),
                SnapshotJson = Json.Write(await SnapshotAsync(db, ev)),
            };
            db.Templates.Add(template);
            // Links the source so its no-shows can be offered later dates from this template.
            ev.TemplateId = template.Id;
            log.Add("template", $"Saved the template '{template.Name}'", eventId: ev.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { template.Id });
        });

        api.MapPatch("/templates/{id:guid}", async (Guid id, TemplateBody body, AppDbContext db) =>
        {
            var template = await db.Templates.SingleOrDefaultAsync(t => t.Id == id) ?? throw AppError.NotFound();
            template.Name = Http.Required(body.Name, "name", "a name", 150);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapDelete("/templates/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var template = await db.Templates.SingleOrDefaultAsync(t => t.Id == id) ?? throw AppError.NotFound();
            db.Templates.Remove(template);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPost("/templates/{id:guid}/create-event", async (Guid id, FromTemplate body, AppDbContext db, ActivityLog log, ClaimsPrincipal me) =>
        {
            var template = await db.Templates.SingleOrDefaultAsync(t => t.Id == id) ?? throw AppError.NotFound();
            var s = Json.Read<Snapshot>(template.SnapshotJson, null!);
            var start = body.StartLocal is { } local ? UkTime.FromLocal(local)
                : throw new AppError("Choose a date and time.", errorField: "startLocal");
            if (start <= DateTimeOffset.UtcNow) throw new AppError("Choose a date in the future.", errorField: "startLocal");
            var ev = await CreateFromAsync(db, s, id, start, Http.Optional(body.Venue ?? s.Venue), me.UserId());
            // Picking a date and venue is all a repeat course needs, so it goes live straight away.
            ev.Status = EventStatus.Published;
            log.Add("event", $"Published {ev.Title} from a template", eventId: ev.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { ev.Id });
        });
    }
}
