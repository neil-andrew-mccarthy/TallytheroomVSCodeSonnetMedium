using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public record NewDeal(Guid ContactId, Guid? AssigneeId, int? ValuePence);
public record BulkDeals(Guid? SourceEventId, List<NewDeal>? Deals);
public record DealUpdate(DealStage? Stage, int? ValuePence, Guid? AssigneeId);
public record CampaignBody(string? Name, Segment? Segment, Guid? EventId, string? Subject, string? Body, bool SmartTiming);

public static class SalesEndpoints
{
    private static int Value(int? pence) => pence is null ? 0 : pence is >= 0 and <= 1_000_000_000
        ? pence.Value : throw new AppError("Enter a value of £0 or more.", errorField: "valuePence");

    public static void MapSalesEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/deals", async (AppDbContext db) =>
            await db.Deals.OrderByDescending(d => d.CreatedAt).Select(d => new
            {
                d.Id, d.ContactId, d.Stage, d.ValuePence, d.AssigneeId, d.SourceEventId,
                Contact = (d.Contact!.FirstName + " " + d.Contact.LastName).Trim() == ""
                    ? d.Contact.Email : (d.Contact.FirstName + " " + d.Contact.LastName).Trim(),
                d.Contact.Company,
                SourceEvent = db.Events.Where(e => e.Id == d.SourceEventId).Select(e => e.Title).FirstOrDefault(),
                Assignee = db.Users.Where(u => u.Id == d.AssigneeId).Select(u => u.Name).FirstOrDefault(),
            }).ToListAsync());

        // Creating deals from the handoff also emails assignees and thanks the attendees.
        api.MapPost("/deals/bulk", async (BulkDeals body, AppDbContext db, Emails emails, ActivityLog log, Scoring scoring) =>
        {
            var requested = (body.Deals ?? []).DistinctBy(d => d.ContactId).ToList();
            var ids = requested.Select(d => d.ContactId).ToList();
            var contacts = await db.Contacts.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
            var users = await db.Users.ToDictionaryAsync(u => u.Id);
            if (requested.Any(d => !contacts.ContainsKey(d.ContactId) || (d.AssigneeId is { } a && !users.ContainsKey(a))))
                throw AppError.NotFound();
            var source = body.SourceEventId is { } sourceId
                ? await db.Events.SingleOrDefaultAsync(e => e.Id == sourceId) ?? throw AppError.NotFound()
                : null;

            var created = new List<NewDeal>();
            foreach (var d in requested)
            {
                if (source is not null && await db.Deals.AnyAsync(x => x.ContactId == d.ContactId && x.SourceEventId == source.Id))
                    continue;
                db.Deals.Add(new Deal
                {
                    ContactId = d.ContactId, AssigneeId = d.AssigneeId, ValuePence = Value(d.ValuePence), SourceEventId = source?.Id,
                });
                contacts[d.ContactId].LastActivityAt = DateTimeOffset.UtcNow;
                log.Add("deal", source is null ? "Deal created" : $"Deal created from {source.Title}", d.ContactId, source?.Id);
                created.Add(d);
            }
            foreach (var mine in created.Where(d => d.AssigneeId != null).GroupBy(d => d.AssigneeId!.Value))
            {
                var names = string.Join("\n", mine.Select(d => $"- {contacts[d.ContactId].FullName}"));
                emails.QueueSystem(EmailType.DealAssigned, users[mine.Key].Email, "New deals assigned to you",
                    $"Hi {users[mine.Key].Name},\n\nThese are yours to follow up:\n{names}\n\n{emails.PublicUrl}/pipeline");
            }
            if (source is { Status: EventStatus.Closed, ThankYouSentAt: null })
            {
                var org = await db.Organisations.SingleAsync();
                var attended = await db.Registrations.Include(r => r.Contact)
                    .Where(r => r.EventId == source.Id && r.Status == RegistrationStatus.Attended).ToListAsync();
                foreach (var reg in attended)
                    await emails.QueueForContactAsync(EmailType.ThankYou, reg.Contact!, source, reg, org);
                source.ThankYouSentAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync();
            await scoring.RecalculateAsync(created.Select(d => d.ContactId).ToList());
            return Results.Ok(new { created = created.Count });
        });

        api.MapPatch("/deals/{id:guid}", async (Guid id, DealUpdate u, AppDbContext db, ActivityLog log) =>
        {
            var deal = await db.Deals.SingleOrDefaultAsync(d => d.Id == id) ?? throw AppError.NotFound();
            if (u.ValuePence is not null) deal.ValuePence = Value(u.ValuePence);
            if (u.AssigneeId is { } assignee)
            {
                if (assignee == Guid.Empty) deal.AssigneeId = null;
                else if (await db.Users.AnyAsync(x => x.Id == assignee)) deal.AssigneeId = assignee;
                else throw AppError.NotFound();
            }
            if (u.Stage is { } stage && stage != deal.Stage)
            {
                deal.Stage = stage;
                deal.ClosedAt = stage is DealStage.Won or DealStage.Lost ? DateTimeOffset.UtcNow : null;
                log.Add("deal", $"Deal moved to {stage}", deal.ContactId, deal.SourceEventId);
            }
            else log.Add("deal", "Deal updated", deal.ContactId, deal.SourceEventId);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapGet("/campaigns", async (AppDbContext db) =>
            await db.Campaigns.OrderByDescending(c => c.CreatedAt).Select(c => new
            {
                c.Id, c.Name, c.Status, c.SmartTiming, c.CreatedAt, c.EventId,
                Event = db.Events.Where(e => e.Id == c.EventId).Select(e => e.Title).FirstOrDefault(),
                Queued = db.EmailSends.Count(s => s.CampaignId == c.Id),
                Sent = db.EmailSends.Count(s => s.CampaignId == c.Id && s.SentAt != null),
                Opened = db.EmailSends.Count(s => s.CampaignId == c.Id && s.OpenedAt != null),
                Clicked = db.EmailSends.Count(s => s.CampaignId == c.Id && s.ClickedAt != null),
            }).ToListAsync());

        api.MapPost("/campaigns/segment-preview", async (Segment segment, AppDbContext db) =>
        {
            var query = db.Matching(segment);
            return Results.Ok(new
            {
                count = await query.CountAsync(),
                sample = await query.OrderBy(c => c.Email).Take(10).Select(c => new { c.FirstName, c.LastName, c.Email }).ToListAsync(),
            });
        });

        api.MapPost("/campaigns", async (CampaignBody body, AppDbContext db, ActivityLog log) =>
        {
            var eventId = body.EventId ?? throw new AppError("Choose the event you are inviting people to.", errorField: "eventId");
            if (!await db.Events.AnyAsync(e => e.Id == eventId)) throw AppError.NotFound();
            var template = new EmailTemplate
            {
                Type = EmailType.Invite,
                Subject = Http.Required(body.Subject, "subject", "a subject", 200),
                Body = Http.Required(body.Body, "body", "the message", 5000),
            };
            // Never invite someone already booked on the event.
            var segment = (body.Segment ?? new Segment()) with { NotRegisteredEventId = eventId };
            var campaign = new Campaign
            {
                Name = Http.Required(body.Name, "name", "a campaign name", 150), SegmentJson = Json.Write(segment),
                TemplateId = template.Id, EventId = eventId, SmartTiming = body.SmartTiming,
            };
            db.EmailTemplates.Add(template);
            db.Campaigns.Add(campaign);
            log.Add("campaign", $"Created the campaign '{campaign.Name}'", eventId: eventId);
            await db.SaveChangesAsync();
            return Results.Ok(new { campaign.Id });
        });

        api.MapPost("/campaigns/{id:guid}/send", async (Guid id, bool? smart, AppDbContext db, Emails emails, ActivityLog log) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            // Locked so that a double click cannot send twice.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM campaigns WHERE id = {id} FOR UPDATE");
            var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.Id == id) ?? throw AppError.NotFound();
            if (campaign.Status == CampaignStatus.Sent) throw new AppError("This campaign has already been sent.", 409);
            var ev = await db.Events.SingleOrDefaultAsync(e => e.Id == campaign.EventId) ?? throw AppError.NotFound();
            if (ev.Status != EventStatus.Published || ev.StartAt <= DateTimeOffset.UtcNow)
                throw new AppError("Invitations need a published event in the future.", 409);
            var template = await db.EmailTemplates.SingleAsync(t => t.Id == campaign.TemplateId);
            var org = await db.Organisations.SingleAsync();
            var contacts = await db.Matching(Json.Read(campaign.SegmentJson, new Segment())).ToListAsync();
            campaign.SmartTiming = smart ?? campaign.SmartTiming;
            var now = DateTimeOffset.UtcNow;
            foreach (var contact in contacts)
            {
                var when = campaign.SmartTiming ? SegmentQuery.SmartSendTime(contact.BestSendHour, now) : now;
                // An invitation arriving after the event is useless, so those go now.
                if (when >= ev.StartAt) when = now;
                await emails.QueueForContactAsync(EmailType.Invite, contact, ev, null, org,
                    (template.Subject, template.Body), when, campaign.Id);
            }
            campaign.Status = CampaignStatus.Sent;
            log.Add("campaign", $"Sent '{campaign.Name}' to {contacts.Count} contacts", eventId: ev.Id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { queued = contacts.Count });
        });
    }
}
