using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public interface IEmailSender
{
    /// <summary>Returns the provider's message id, if it has one.</summary>
    Task<string?> SendAsync(EmailSend email, string fromName, CancellationToken ct);
}

/// <summary>Local development: everything goes to Mailpit.</summary>
public class SmtpEmailSender(IConfiguration config) : IEmailSender
{
    public async Task<string?> SendAsync(EmailSend email, string fromName, CancellationToken ct)
    {
        var message = new MimeMessage { Subject = email.Subject };
        message.From.Add(new MailboxAddress(fromName, config["Email:From"] ?? "events@example.test"));
        message.To.Add(MailboxAddress.Parse(email.ToEmail));
        if (email.UnsubscribeUrl is { } url) message.Headers.Add(HeaderId.ListUnsubscribe, $"<{url}>");
        var body = new BodyBuilder { HtmlBody = email.Html };
        if (email.Ics is { } ics)
            body.Attachments.Add("event.ics", Encoding.UTF8.GetBytes(ics), new ContentType("text", "calendar"));
        message.Body = body.ToMessageBody();

        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(config["Email:Smtp:Host"] ?? "localhost", config.GetValue("Email:Smtp:Port", 1035),
            MailKit.Security.SecureSocketOptions.None, ct);
        await smtp.SendAsync(message, ct);
        await smtp.DisconnectAsync(true, ct);
        return null;
    }
}

public class ResendEmailSender(HttpClient http, IConfiguration config) : IEmailSender
{
    public async Task<string?> SendAsync(EmailSend email, string fromName, CancellationToken ct)
    {
        var from = config["Email:From"] ?? throw new InvalidOperationException("Email:From is not set.");
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new
            {
                from = $"{fromName.Replace("\"", "").Replace("<", "").Replace(">", "")} <{from}>",
                to = new[] { email.ToEmail },
                subject = email.Subject,
                html = email.Html,
                headers = email.UnsubscribeUrl is null ? null : new Dictionary<string, string>
                {
                    ["List-Unsubscribe"] = $"<{email.UnsubscribeUrl}>",
                },
                attachments = email.Ics is null ? null : new[]
                {
                    new { filename = "event.ics", content = Convert.ToBase64String(Encoding.UTF8.GetBytes(email.Ics)) },
                },
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["Email:ResendApiKey"]);
        // A retry after a lost response must not send twice.
        request.Headers.Add("Idempotency-Key", email.Id.ToString());
        var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Sent>(ct))?.Id;
    }

    private sealed record Sent(string Id);
}

public class Dispatcher(AppDbContext db, IEmailSender sender, ILogger<Dispatcher> logger)
{
    public const int MaxAttempts = 5;

    /// <summary>Claims due emails across all organisations; safe with several workers.</summary>
    public async Task<List<(Guid Id, Guid OrgId)>> ClaimAsync(int limit = 50, CancellationToken ct = default)
    {
        // The application's clock throughout: it set scheduled_at, and the database's may differ slightly.
        var now = DateTimeOffset.UtcNow;
        var lease = now.AddMinutes(5);
        var rows = await db.Database.SqlQuery<Claimed>($"""
            UPDATE email_sends SET scheduled_at = {lease}, attempts = attempts + 1
            WHERE id IN (
                SELECT id FROM email_sends
                WHERE sent_at IS NULL AND scheduled_at <= {now} AND attempts < {MaxAttempts}
                ORDER BY scheduled_at LIMIT {limit} FOR UPDATE SKIP LOCKED)
            RETURNING id, org_id
            """).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.OrgId)).ToList();
    }

    private sealed class Claimed
    {
        public Guid Id { get; set; }
        public Guid OrgId { get; set; }
    }

    /// <summary>Sends one claimed email. The tenant must be its organisation.</summary>
    public async Task SendAsync(Guid id, CancellationToken ct = default)
    {
        var email = await db.EmailSends.SingleAsync(e => e.Id == id, ct);
        var org = await db.Organisations.SingleAsync(ct);
        if (await SkipReasonAsync(email, ct) is { } reason)
        {
            email.Attempts = MaxAttempts;
            email.Error = reason;
        }
        else
        {
            try
            {
                email.ProviderId = await sender.SendAsync(email, org.SenderName, ct);
                email.SentAt = DateTimeOffset.UtcNow;
                email.Error = null;
                if (email.ContactId is not null)
                    db.Activities.Add(new Activity
                    {
                        Type = "email_sent", Description = $"Email sent: {email.Subject}",
                        ContactId = email.ContactId, EventId = email.EventId,
                    });
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(e, "Email {Id} failed on attempt {Attempt}", email.Id, email.Attempts);
                email.Error = e.Message;
                email.ScheduledAt = DateTimeOffset.UtcNow.AddMinutes(Math.Pow(2, email.Attempts));
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<string?> SkipReasonAsync(EmailSend email, CancellationToken ct)
    {
        if (!Emails.IsMarketing(email.Type) || email.ContactId is not { } contactId) return null;
        if (await db.Contacts.AnyAsync(c => c.Id == contactId && c.UnsubscribedAt != null, ct)) return "Unsubscribed";
        if (email.Type == EmailType.Invite && email.EventId is { } eventId && await db.Registrations.AnyAsync(r =>
                r.ContactId == contactId && r.EventId == eventId && r.Status != RegistrationStatus.Cancelled, ct))
            return "Already registered";
        return null;
    }
}
