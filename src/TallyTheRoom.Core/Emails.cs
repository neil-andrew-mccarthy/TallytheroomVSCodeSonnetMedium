using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public partial class Emails(AppDbContext db, ActivityLog log, IConfiguration config)
{
    public string PublicUrl => (config["App:PublicUrl"] ?? "http://localhost:5273").TrimEnd('/');

    /// <summary>Invitations and follow-ups, which stop when someone unsubscribes. The rest concern a booking.</summary>
    public static bool IsMarketing(EmailType type) =>
        type is EmailType.Invite or EmailType.NoShow or EmailType.NoShowFollowUp;

    /// <summary>Types a user can edit, with their starting text.</summary>
    public static readonly Dictionary<EmailType, (string Subject, string Body)> Defaults = new()
    {
        [EmailType.Confirmation] = ("You're booked: {{event_title}}",
            "Hi {{first_name}},\n\nYour place on {{event_title}} is confirmed for {{event_date}} at {{event_time}}, {{venue}}.\n\nA calendar file is attached.\n\nCan't make it? Cancel here: {{cancel_link}}\n\n{{organisation}}"),
        [EmailType.Reminder] = ("Tomorrow: {{event_title}}",
            "Hi {{first_name}},\n\nA reminder that {{event_title}} is on {{event_date}} at {{event_time}}, {{venue}}.\n\nCan't make it? Cancel so someone else can have your place: {{cancel_link}}\n\n{{organisation}}"),
        [EmailType.ThankYou] = ("Thank you for coming to {{event_title}}",
            "Hi {{first_name}},\n\nThank you for joining {{event_title}}. Tell us how it went: {{feedback_link}}\n\n{{organisation}}"),
        [EmailType.NoShow] = ("Sorry we missed you at {{event_title}}",
            "Hi {{first_name}},\n\nWe missed you. The next {{event_title}} is on {{event_date}} at {{event_time}}, {{venue}}.\n\nBook your place in one click: {{rebook_link}}\n\n{{organisation}}"),
        [EmailType.NoShowFollowUp] = ("Still want a place on {{event_title}}?",
            "Hi {{first_name}},\n\nThere is still time to move to {{event_date}}: {{rebook_link}}\n\n{{organisation}}"),
        [EmailType.Invite] = ("Join us: {{event_title}}",
            "Hi {{first_name}},\n\nWe are running {{event_title}} on {{event_date}} at {{venue}}.\n\nBook here: {{event_link}}\n\n{{organisation}}"),
        [EmailType.WaitlistJoined] = ("You're on the waitlist: {{event_title}}",
            "Hi {{first_name}},\n\n{{event_title}} is full, so we have added you to the waitlist. We will email you if a place opens.\n\nLeave the waitlist: {{cancel_link}}\n\n{{organisation}}"),
        [EmailType.WaitlistOffer] = ("A place is free: {{event_title}}",
            "Hi {{first_name}},\n\nA place has opened on {{event_title}} on {{event_date}}. Claim it within 24 hours: {{claim_link}}\n\n{{organisation}}"),
    };

    /// <summary>The event's own wording, else the organisation's, else the default.</summary>
    public async Task<(string Subject, string Body)> TemplateAsync(EmailType type, Guid? eventId, CancellationToken ct = default)
    {
        var saved = await db.EmailTemplates
            .Where(t => t.Type == type && (t.EventId == eventId || t.EventId == null))
            .OrderByDescending(t => t.EventId != null).ThenByDescending(t => t.CreatedAt).ToListAsync(ct);
        // Campaign wording is stored as Invite templates with no event, so never fall back to those.
        var match = type == EmailType.Invite ? null : saved.FirstOrDefault();
        return match is null ? Defaults[type] : (match.Subject, match.Body);
    }

    public async Task<EmailSend> QueueForContactAsync(
        EmailType type, Contact contact, Event ev, Registration? registration, Organisation org,
        (string Subject, string Body)? wording = null, DateTimeOffset? sendAt = null, Guid? campaignId = null,
        CancellationToken ct = default)
    {
        var (subject, body) = wording ?? await TemplateAsync(type, ev.Id, ct);
        var token = registration?.CancelToken;
        var tags = new Dictionary<string, string>
        {
            ["first_name"] = contact.FirstName.Length > 0 ? contact.FirstName : "there",
            ["last_name"] = contact.LastName,
            ["organisation"] = org.SenderName,
            ["event_title"] = ev.Title,
            ["event_date"] = UkTime.Date(ev.StartAt),
            ["event_time"] = UkTime.Time(ev.StartAt),
            ["venue"] = ev.Venue,
            ["event_link"] = $"{PublicUrl}/e/{org.Slug}/{ev.Slug}",
            ["cancel_link"] = token is null ? "" : $"{PublicUrl}/cancel/{token}",
            ["claim_link"] = token is null ? "" : $"{PublicUrl}/claim/{token}",
            ["rebook_link"] = token is null ? "" : $"{PublicUrl}/rebook/{token}",
            ["feedback_link"] = token is null ? "" : $"{PublicUrl}/feedback/{token}",
        };
        var unsubscribe = $"{PublicUrl}/unsubscribe/{contact.UnsubscribeToken}";
        var send = new EmailSend
        {
            Type = type, ContactId = contact.Id, EventId = ev.Id, CampaignId = campaignId, ToEmail = contact.Email,
            Subject = Merge(subject, tags), Html = ToHtml(Merge(body, tags), unsubscribe), UnsubscribeUrl = unsubscribe,
            ScheduledAt = sendAt ?? DateTimeOffset.UtcNow,
            Ics = type == EmailType.Confirmation ? Calendar(ev, org) : null,
        };
        db.EmailSends.Add(send);
        log.Add("email_queued", $"Email queued: {send.Subject}", contact.Id, ev.Id);
        return send;
    }

    /// <summary>Account emails to staff, which have no contact or unsubscribe link.</summary>
    public void QueueSystem(EmailType type, string to, string subject, string body) =>
        db.EmailSends.Add(new EmailSend { Type = type, ToEmail = to, Subject = subject, Html = ToHtml(body, null) });

    public static string Merge(string text, IReadOnlyDictionary<string, string> tags) =>
        MergeTag().Replace(text, m => tags.GetValueOrDefault(m.Groups[1].Value, m.Value));

    /// <summary>Everything is encoded, so nothing typed by a user or attendee can inject markup.</summary>
    public static string ToHtml(string body, string? unsubscribeUrl)
    {
        var html = new StringBuilder("<div style=\"font-family:Arial,sans-serif;font-size:15px;line-height:1.5\">");
        foreach (var paragraph in body.Replace("\r\n", "\n").Split("\n\n"))
        {
            var encoded = WebUtility.HtmlEncode(paragraph).Replace("\n", "<br>");
            html.Append("<p>").Append(Url().Replace(encoded, "<a href=\"$0\">$0</a>")).Append("</p>");
        }
        if (unsubscribeUrl is not null)
            html.Append($"<p style=\"font-size:12px\"><a href=\"{WebUtility.HtmlEncode(unsubscribeUrl)}\">Unsubscribe</a></p>");
        return html.Append("</div>").ToString();
    }

    public static string Calendar(Event ev, Organisation org)
    {
        static string Stamp(DateTimeOffset d) => d.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'");
        static string Text(string s) =>
            s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        return string.Join("\r\n",
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//TallyTheRoom//EN", "METHOD:PUBLISH", "BEGIN:VEVENT",
            $"UID:{ev.Id}@tallytheroom", $"DTSTAMP:{Stamp(DateTimeOffset.UtcNow)}",
            $"DTSTART:{Stamp(ev.StartAt)}", $"DTEND:{Stamp(ev.EndAt)}",
            $"SUMMARY:{Text(ev.Title)}", $"LOCATION:{Text(ev.Venue)}", $"DESCRIPTION:{Text(org.Name)}",
            "END:VEVENT", "END:VCALENDAR", "");
    }

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex MergeTag();

    [GeneratedRegex(@"https?://[^\s<]+[^\s<.,)]")]
    private static partial Regex Url();
}
