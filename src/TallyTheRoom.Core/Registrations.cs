using Microsoft.EntityFrameworkCore;
using Npgsql;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public record Attendee(
    string Email, string? FirstName = null, string? LastName = null, string? Phone = null,
    string? Company = null, string? JobTitle = null, string? DietaryNeeds = null);

public class Registrations(AppDbContext db, Emails emails, Scoring scoring, ActivityLog log)
{
    public static readonly RegistrationStatus[] Seated =
        [RegistrationStatus.Registered, RegistrationStatus.Attended, RegistrationStatus.NoShow];

    /// <summary>Places taken, counting unexpired waitlist offers so an offered place cannot be sold twice.</summary>
    public Task<int> SeatsTakenAsync(Guid eventId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return db.Registrations.CountAsync(r => r.EventId == eventId && (Seated.Contains(r.Status)
            || (r.Status == RegistrationStatus.Waitlisted && r.OfferExpiresAt > now)), ct);
    }

    /// <summary>Runs work while holding the event's row lock, so capacity checks cannot race.</summary>
    public async Task<T> LockedAsync<T>(Guid eventId, Func<Event, Organisation, Task<T>> work, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM events WHERE id = {eventId} FOR UPDATE", ct);
                var ev = await db.Events.SingleOrDefaultAsync(e => e.Id == eventId, ct) ?? throw AppError.NotFound();
                await db.Entry(ev).ReloadAsync(ct);
                var org = await db.Organisations.SingleAsync(ct);
                var result = await work(ev, org);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return result;
            }
            // The same new email registering for two events at once: the second try finds the contact.
            catch (DbUpdateException e) when (attempt < 3 && e.InnerException is PostgresException { SqlState: "23505" })
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<Contact> FindOrCreateContactAsync(Attendee a, CancellationToken ct = default)
    {
        var email = a.Email.Trim().ToLowerInvariant();
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.Email == email, ct);
        if (contact is null)
        {
            contact = new Contact { Email = email, UnsubscribeToken = Tokens.New() };
            db.Contacts.Add(contact);
        }
        // Fill blanks only: an anonymous form must not overwrite what is already held.
        static string Keep(string current, string? incoming) => current.Length > 0 ? current : incoming?.Trim() ?? "";
        contact.FirstName = Keep(contact.FirstName, a.FirstName);
        contact.LastName = Keep(contact.LastName, a.LastName);
        contact.Phone = Keep(contact.Phone, a.Phone);
        contact.Company = Keep(contact.Company, a.Company);
        contact.JobTitle = Keep(contact.JobTitle, a.JobTitle);
        contact.DietaryNeeds = Keep(contact.DietaryNeeds, a.DietaryNeeds);
        contact.UpdatedAt = DateTimeOffset.UtcNow;
        return contact;
    }

    public async Task<Registration> RegisterAsync(
        Guid eventId, Attendee attendee, Dictionary<string, string> answers, RegistrationSource source,
        bool consent, CancellationToken ct = default)
    {
        var registration = await LockedAsync(eventId, async (ev, org) =>
        {
            var now = DateTimeOffset.UtcNow;
            if (source == RegistrationSource.Public && (ev.Status != EventStatus.Published || ev.EndAt <= now))
                throw new AppError("Registration for this event is closed.", 409);

            var contact = await FindOrCreateContactAsync(attendee, ct);
            if (consent)
            {
                contact.GdprConsentAt = now;
            }
            var existing = await db.Registrations.SingleOrDefaultAsync(r => r.EventId == ev.Id && r.ContactId == contact.Id, ct);
            if (existing is not null && existing.Status != RegistrationStatus.Cancelled) return existing;

            var full = await SeatsTakenAsync(ev.Id, ct) >= ev.Capacity;
            var reg = existing ?? new Registration { EventId = ev.Id, ContactId = contact.Id, CancelToken = Tokens.New() };
            if (existing is null) db.Registrations.Add(reg);
            reg.Status = full ? RegistrationStatus.Waitlisted : RegistrationStatus.Registered;
            reg.AnswersJson = Json.Write(answers);
            reg.Source = source;
            reg.CreatedAt = now;
            reg.OfferExpiresAt = null;
            // Booked inside the last day: the confirmation serves as the reminder.
            reg.ReminderQueuedAt = ev.StartAt - now < TimeSpan.FromHours(24) ? now : null;

            var questions = Json.Form(ev.FormFieldsJson).Questions;
            if (questions.Any(q => IsInHouseYes(q, answers.GetValueOrDefault(q.Id)))) contact.InterestedInHouse = true;

            contact.LastActivityAt = now;
            log.Add("registration", $"{(full ? "Joined the waitlist for" : "Registered for")} {ev.Title}", contact.Id, ev.Id);
            if (ev.EndAt > now)
                await emails.QueueForContactAsync(full ? EmailType.WaitlistJoined : EmailType.Confirmation, contact, ev, reg, org, ct: ct);
            return reg;
        }, ct);
        await scoring.RecalculateAsync([registration.ContactId], ct);
        return registration;
    }

    private static bool IsInHouseYes(Question q, string? answer) =>
        (q.InHouseInterest || q.Label.Contains("in-house", StringComparison.OrdinalIgnoreCase))
        && !string.IsNullOrWhiteSpace(answer)
        && !answer.Trim().Equals("no", StringComparison.OrdinalIgnoreCase)
        && !answer.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>Offers free places to the waitlist in joining order. Call inside LockedAsync after saving.</summary>
    public async Task FillSpacesAsync(Event ev, Organisation org, CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
        var now = DateTimeOffset.UtcNow;
        if (ev.Status != EventStatus.Published || ev.StartAt <= now) return;
        var free = ev.Capacity - await SeatsTakenAsync(ev.Id, ct);
        if (free <= 0) return;
        var next = await db.Registrations.Include(r => r.Contact)
            .Where(r => r.EventId == ev.Id && r.Status == RegistrationStatus.Waitlisted && r.OfferExpiresAt == null)
            .OrderBy(r => r.CreatedAt).Take(free).ToListAsync(ct);
        foreach (var reg in next)
        {
            var expires = now.AddHours(24);
            reg.OfferExpiresAt = expires < ev.StartAt ? expires : ev.StartAt;
            log.Add("waitlist_offer", $"Offered a place on {ev.Title}", reg.ContactId, ev.Id);
            await emails.QueueForContactAsync(EmailType.WaitlistOffer, reg.Contact!, ev, reg, org, ct: ct);
        }
    }

    private async Task<Guid> EventOfAsync(Guid registrationId, CancellationToken ct) =>
        await db.Registrations.Where(r => r.Id == registrationId).Select(r => (Guid?)r.EventId).SingleOrDefaultAsync(ct)
        ?? throw AppError.NotFound();

    private async Task<Registration> LoadAsync(Guid id, CancellationToken ct)
    {
        var reg = await db.Registrations.Include(r => r.Contact).SingleOrDefaultAsync(r => r.Id == id, ct)
                  ?? throw AppError.NotFound();
        await db.Entry(reg).ReloadAsync(ct);
        return reg;
    }

    public async Task SetStatusAsync(Guid id, RegistrationStatus status, CancellationToken ct = default)
    {
        var contactId = await LockedAsync(await EventOfAsync(id, ct), async (ev, org) =>
        {
            var reg = await LoadAsync(id, ct);
            var from = reg.Status;
            if (from == status) return reg.ContactId;

            var held = Seated.Contains(from) || reg.OfferExpiresAt > DateTimeOffset.UtcNow;
            if (Seated.Contains(status) && !held && await SeatsTakenAsync(ev.Id, ct) >= ev.Capacity)
                throw new AppError("The event is full. Raise the capacity or free a place first.", 409);

            reg.Status = status;
            reg.OfferExpiresAt = null;
            if (status is RegistrationStatus.Attended or RegistrationStatus.NoShow)
                reg.Contact!.LastActivityAt = DateTimeOffset.UtcNow;
            log.Add("attendance", $"{Label(status)}: {ev.Title}", reg.ContactId, ev.Id);
            if (status == RegistrationStatus.Registered
                && from is RegistrationStatus.Waitlisted or RegistrationStatus.Cancelled && ev.EndAt > DateTimeOffset.UtcNow)
                await emails.QueueForContactAsync(EmailType.Confirmation, reg.Contact!, ev, reg, org, ct: ct);
            if (!Seated.Contains(status)) await FillSpacesAsync(ev, org, ct);
            return reg.ContactId;
        }, ct);
        await scoring.RecalculateAsync([contactId], ct);
    }

    private static string Label(RegistrationStatus s) => s == RegistrationStatus.NoShow ? "No-show" : s.ToString();

    /// <summary>The attendee's own cancel link.</summary>
    public async Task CancelAsync(Guid id, CancellationToken ct = default)
    {
        var status = await db.Registrations.Where(r => r.Id == id).Select(r => r.Status).SingleAsync(ct);
        if (status == RegistrationStatus.Cancelled) return;
        if (status is RegistrationStatus.Attended or RegistrationStatus.NoShow)
            throw new AppError("This event has already taken place.", 409);
        await SetStatusAsync(id, RegistrationStatus.Cancelled, ct);
    }

    public async Task ClaimAsync(Guid id, CancellationToken ct = default)
    {
        var contactId = await LockedAsync(await EventOfAsync(id, ct), async (ev, org) =>
        {
            var reg = await LoadAsync(id, ct);
            if (reg.Status == RegistrationStatus.Registered) return reg.ContactId;
            if (reg.Status != RegistrationStatus.Waitlisted || !(reg.OfferExpiresAt > DateTimeOffset.UtcNow)
                || ev.Status != EventStatus.Published)
                throw new AppError("This offer has expired.", 409);
            reg.Status = RegistrationStatus.Registered;
            reg.OfferExpiresAt = null;
            log.Add("registration", $"Claimed a waitlist place on {ev.Title}", reg.ContactId, ev.Id);
            await emails.QueueForContactAsync(EmailType.Confirmation, reg.Contact!, ev, reg, org, ct: ct);
            return reg.ContactId;
        }, ct);
        await scoring.RecalculateAsync([contactId], ct);
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        var contactId = await LockedAsync(await EventOfAsync(id, ct), async (ev, org) =>
        {
            var reg = await LoadAsync(id, ct);
            db.Registrations.Remove(reg);
            log.Add("registration", $"Removed from {ev.Title}", reg.ContactId, ev.Id);
            await FillSpacesAsync(ev, org, ct);
            return reg.ContactId;
        }, ct);
        await scoring.RecalculateAsync([contactId], ct);
    }

    /// <summary>Books the same person onto another event, then cancels this booking.</summary>
    public async Task MoveAsync(Guid id, Guid targetEventId, CancellationToken ct = default)
    {
        var reg = await db.Registrations.AsNoTracking().Include(r => r.Contact).SingleOrDefaultAsync(r => r.Id == id, ct)
                  ?? throw AppError.NotFound();
        if (reg.EventId == targetEventId) return;
        await RegisterAsync(targetEventId, new Attendee(reg.Contact!.Email), Json.Answers(reg.AnswersJson),
            RegistrationSource.Manual, false, ct);
        await SetStatusAsync(id, RegistrationStatus.Cancelled, ct);
    }
}
