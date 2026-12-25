using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public record Segment(
    List<WarmthStatus>? Warmth = null, string? Tag = null, Guid? AttendedEventId = null,
    string? AttendedTitle = null, Guid? NotRegisteredEventId = null);

public static class SegmentQuery
{
    /// <summary>One query for both the preview count and the send, so they always agree.</summary>
    public static IQueryable<Contact> Matching(this AppDbContext db, Segment s)
    {
        var query = db.Contacts.Where(c => c.UnsubscribedAt == null);
        if (s.Warmth is { Count: > 0 } warmth) query = query.Where(c => warmth.Contains(c.WarmthStatus));
        if (!string.IsNullOrWhiteSpace(s.Tag)) query = query.Where(c => c.Tags.Contains(s.Tag.Trim()));
        if (s.AttendedEventId is { } attended)
            query = query.Where(c => db.Registrations.Any(r =>
                r.ContactId == c.Id && r.EventId == attended && r.Status == RegistrationStatus.Attended));
        if (!string.IsNullOrWhiteSpace(s.AttendedTitle))
        {
            var like = $"%{s.AttendedTitle.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            query = query.Where(c => db.Registrations.Any(r => r.ContactId == c.Id
                && r.Status == RegistrationStatus.Attended && EF.Functions.ILike(r.Event!.Title, like, "\\")));
        }
        if (s.NotRegisteredEventId is { } excluded)
            query = query.Where(c => !db.Registrations.Any(r =>
                r.ContactId == c.Id && r.EventId == excluded && r.Status != RegistrationStatus.Cancelled));
        return query;
    }

    /// <summary>The contact's usual opening hour (UK time), else Tuesday at 10:00.</summary>
    public static DateTimeOffset SmartSendTime(int? bestHour, DateTimeOffset now)
    {
        var local = UkTime.ToLocal(now);
        var when = local.Date.AddHours(bestHour ?? 10);
        while (when <= local || (bestHour is null && when.DayOfWeek != DayOfWeek.Tuesday)) when = when.AddDays(1);
        return UkTime.FromLocal(when);
    }
}
