using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public record ScoreInput(int Attended, int Bookings, int Clicks, bool InHouse, int NoShows, int DaysIdle);

public class Scoring(AppDbContext db, ActivityLog log)
{
    public static int Score(ScoreInput i)
    {
        var score = i.Attended * 20
                    + Math.Max(0, i.Bookings - 1) * 15
                    + i.Clicks * 5
                    + (i.InHouse ? 25 : 0)
                    - i.NoShows * 10
                    - (i.DaysIdle >= 90 ? 10 * ((i.DaysIdle - 90) / 30 + 1) : 0);
        return Math.Clamp(score, 0, 100);
    }

    public static WarmthStatus Status(int score) =>
        score >= 70 ? WarmthStatus.Hot : score >= 40 ? WarmthStatus.Warm : WarmthStatus.Cold;

    /// <summary>Recalculates from saved data, so save the triggering change first.</summary>
    public async Task RecalculateAsync(IReadOnlyCollection<Guid> contactIds, CancellationToken ct = default)
    {
        if (contactIds.Count == 0) return;
        var contacts = await db.Contacts.Where(c => contactIds.Contains(c.Id)).ToListAsync(ct);
        var bookings = (await db.Registrations
                .Where(r => contactIds.Contains(r.ContactId)
                            && r.Status != RegistrationStatus.Cancelled && r.Status != RegistrationStatus.Waitlisted)
                .Select(r => new { r.ContactId, r.Status }).ToListAsync(ct))
            .ToLookup(r => r.ContactId, r => r.Status);
        var clicks = await db.EmailSends
            .Where(s => s.ContactId != null && contactIds.Contains(s.ContactId.Value) && s.ClickedAt != null)
            .GroupBy(s => s.ContactId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

        foreach (var contact in contacts)
        {
            var mine = bookings[contact.Id].ToList();
            var score = Score(new ScoreInput(
                mine.Count(s => s == RegistrationStatus.Attended), mine.Count, clicks.GetValueOrDefault(contact.Id),
                contact.InterestedInHouse, mine.Count(s => s == RegistrationStatus.NoShow),
                (int)(DateTimeOffset.UtcNow - contact.LastActivityAt).TotalDays));
            var status = Status(score);
            if (score != contact.WarmthScore)
                log.Add("score", $"Warmth score {contact.WarmthScore} → {score} ({status})", contact.Id);
            contact.WarmthScore = score;
            contact.WarmthStatus = status;
        }
        await db.SaveChangesAsync(ct);
    }
}
