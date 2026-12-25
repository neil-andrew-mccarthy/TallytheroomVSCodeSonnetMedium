using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

/// <summary>Scheduled work for one organisation; the tenant must already be set.</summary>
public class Jobs(AppDbContext db, Emails emails, Registrations registrations, Scoring scoring, ActivityLog log)
{
    public async Task RunFrequentAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await ExpireOffersAsync(now, ct);
        await RemindersAsync(now, ct);
        await NoShowsAsync(now, ct);
    }

    public async Task ExpireOffersAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var eventIds = await db.Registrations
            .Where(r => r.Status == RegistrationStatus.Waitlisted && r.OfferExpiresAt <= now)
            .Select(r => r.EventId).Distinct().ToListAsync(ct);
        foreach (var eventId in eventIds)
        {
            await registrations.LockedAsync(eventId, async (ev, org) =>
            {
                var lapsed = await db.Registrations.Where(r => r.EventId == eventId
                    && r.Status == RegistrationStatus.Waitlisted && r.OfferExpiresAt <= now).ToListAsync(ct);
                foreach (var reg in lapsed)
                {
                    reg.Status = RegistrationStatus.Cancelled;
                    reg.OfferExpiresAt = null;
                    log.Add("waitlist_expired", $"Waitlist offer for {ev.Title} expired", reg.ContactId, ev.Id);
                }
                await registrations.FillSpacesAsync(ev, org, ct);
                return true;
            }, ct);
        }
    }

    public async Task RemindersAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var due = await db.Registrations.Include(r => r.Contact).Include(r => r.Event)
            .Where(r => r.Status == RegistrationStatus.Registered && r.ReminderQueuedAt == null
                && r.Event!.Status == EventStatus.Published && r.Event.StartAt > now && r.Event.StartAt <= now.AddHours(24))
            .ToListAsync(ct);
        if (due.Count == 0) return;
        var org = await db.Organisations.SingleAsync(ct);
        foreach (var reg in due)
        {
            reg.ReminderQueuedAt = now;
            await emails.QueueForContactAsync(EmailType.Reminder, reg.Contact!, reg.Event!, reg, org, ct: ct);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The next open date of the same course: same template, or failing that the same title.</summary>
    public Task<Event?> NextDateAsync(Event ev, DateTimeOffset now, CancellationToken ct = default) =>
        db.Events.Where(e => e.Id != ev.Id && e.Status == EventStatus.Published && e.StartAt > now
                && ((ev.TemplateId != null && e.TemplateId == ev.TemplateId) || e.Title == ev.Title))
            .OrderBy(e => e.StartAt).FirstOrDefaultAsync(ct);

    public async Task NoShowsAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var due = await db.Registrations.Include(r => r.Contact).Include(r => r.Event)
            .Where(r => r.Status == RegistrationStatus.NoShow && r.Event!.NoShowRecovery
                && r.Event.EndAt <= now.AddHours(-2) && r.Event.EndAt > now.AddDays(-14)
                && (r.NoShowSentAt == null || (r.NoShowFollowUpSentAt == null && r.NoShowSentAt <= now.AddDays(-3))))
            .ToListAsync(ct);
        if (due.Count == 0) return;
        var org = await db.Organisations.SingleAsync(ct);
        foreach (var reg in due)
        {
            var next = await NextDateAsync(reg.Event!, now, ct);
            if (next is null || reg.Contact!.UnsubscribedAt != null) continue;
            var rebooked = await db.Registrations.AnyAsync(r => r.ContactId == reg.ContactId
                && r.EventId == next.Id && r.Status != RegistrationStatus.Cancelled, ct);
            var followUp = reg.NoShowSentAt != null;
            if (followUp) reg.NoShowFollowUpSentAt = now;
            else reg.NoShowSentAt = now;
            if (rebooked) continue;

            // The wording comes from the missed event; the date and venue from the next one.
            var type = followUp ? EmailType.NoShowFollowUp : EmailType.NoShow;
            await emails.QueueForContactAsync(type, reg.Contact, next, reg, org,
                wording: await emails.TemplateAsync(type, reg.EventId, ct), ct: ct);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task NightlyAsync(CancellationToken ct = default)
    {
        foreach (var batch in (await db.Contacts.Select(c => c.Id).ToListAsync(ct)).Chunk(500))
        {
            await scoring.RecalculateAsync(batch, ct);
            db.ChangeTracker.Clear();
        }
    }
}
