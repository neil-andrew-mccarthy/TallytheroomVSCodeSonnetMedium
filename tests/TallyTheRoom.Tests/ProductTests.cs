using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TallyTheRoom.Api.Endpoints;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Tests;

public class ProductTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<JsonElement> ImportAsync(HttpClient client, string filename, byte[] bytes)
    {
        var preview = await client.PostAsync("/api/import/preview", Flow.Upload(filename, bytes));
        preview.EnsureSuccessStatusCode();
        var mapping = (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mapping").GetRawText();
        var commit = await client.PostAsync("/api/import/commit", Flow.Upload(filename, bytes, mapping));
        Assert.True(commit.IsSuccessStatusCode, await commit.Content.ReadAsStringAsync());
        return await commit.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Two_thousand_rows_import_in_under_30_seconds_without_duplicates()
    {
        var (client, _) = await factory.SignUpAsync();
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("History");
        string[] headers = ["E-mail Address", "Forename", "Surname", "Organisation", "Course"];
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).SetValue(headers[c]);
        for (var i = 0; i < 2000; i++)
        {
            // 1,500 people, a quarter of them appearing twice with different capitals; 10 rows unusable.
            var email = i < 10 ? "not-an-email" : $" {(i % 2 == 0 ? "Person" : "PERSON")}{i % 1500}@Example.test ";
            string[] row = [email, "Alex", "Smith", "Acme", i % 2 == 0 ? "First-Time Manager" : "Coaching"];
            for (var c = 0; c < row.Length; c++) sheet.Cell(i + 2, c + 1).SetValue(row[c]);
        }
        using var buffer = new MemoryStream();
        book.SaveAs(buffer);

        var timer = Stopwatch.StartNew();
        var summary = await ImportAsync(client, "history.xlsx", buffer.ToArray());

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(30), $"took {timer.Elapsed}");
        Assert.Equal(10, summary.GetProperty("skipped").GetInt32());
        Assert.Equal(1500, summary.GetProperty("created").GetInt32());
        Assert.Equal(490, summary.GetProperty("merged").GetInt32());
        Assert.Equal(1500, (await client.Get("/api/contacts")).GetProperty("total").GetInt32());

        var again = await ImportAsync(client, "history.xlsx", buffer.ToArray());
        Assert.Equal(0, again.GetProperty("created").GetInt32());
    }

    [Fact]
    public async Task Semicolon_csv_with_full_names_and_an_old_encoding_imports()
    {
        var (client, _) = await factory.SignUpAsync();
        var csv = Encoding.Latin1.GetBytes("Name;Email;Company\nZoë Brontë;zoe@example.test;Café Ltd\n");

        await ImportAsync(client, "old.csv", csv);

        var row = (await client.Get("/api/contacts?q=zoe")).GetProperty("rows")[0];
        Assert.Equal("Zoë", row.GetProperty("firstName").GetString());
        Assert.Equal("Brontë", row.GetProperty("lastName").GetString());
        Assert.Equal("Café Ltd", row.GetProperty("company").GetString());
    }

    [Fact]
    public async Task Same_email_on_a_second_event_updates_one_contact_and_custom_answers_export()
    {
        var (client, _) = await factory.SignUpAsync();
        var question = new { id = "q1", label = "Interested in in-house training?", type = "checkbox", required = false, inHouseInterest = true };
        var form = new { form = new { fields = new { firstName = new { enabled = true, required = true } }, questions = new[] { question } } };
        var (first, path) = await client.PublishEventAsync("Course A", extra: form);
        var (_, secondPath) = await client.PublishEventAsync("Course B");
        var anonymous = factory.NewClient();

        (await anonymous.PostAsJsonAsync($"{path}/register",
            new { fields = new { email = "=sam@example.test", firstName = "=HYPERLINK(1)" }, answers = new { q1 = "Yes" }, consent = true }))
            .EnsureSuccessStatusCode();
        (await anonymous.RegisterAsync(secondPath, "=SAM@example.test")).EnsureSuccessStatusCode();

        var contacts = await client.Get("/api/contacts");
        Assert.Equal(1, contacts.GetProperty("total").GetInt32());
        // In-house interest 25 + one repeat booking 15.
        Assert.Equal(40, contacts.GetProperty("rows")[0].GetProperty("warmthScore").GetInt32());

        var csv = await client.GetStringAsync($"/api/export/attendees?eventId={first}&format=csv");
        Assert.Contains("Interested in in-house training?", csv);
        Assert.Contains("'=HYPERLINK(1)", csv);
        Assert.Matches(@"\d{2}/\d{2}/\d{4}", csv);
    }

    [Fact]
    public async Task Registration_needs_consent_and_required_fields()
    {
        var (client, _) = await factory.SignUpAsync();
        var (_, path) = await client.PublishEventAsync();
        var anonymous = factory.NewClient();

        var noConsent = await anonymous.PostAsJsonAsync($"{path}/register", new { fields = new { email = "a@example.test" }, consent = false });
        var noName = await anonymous.PostAsJsonAsync($"{path}/register", new { fields = new { email = "a@example.test" }, consent = true });

        Assert.Equal(HttpStatusCode.BadRequest, noConsent.StatusCode);
        Assert.Contains("consent", await noConsent.Content.ReadAsStringAsync());
        Assert.Contains("firstName", await noName.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Twenty_simultaneous_registrations_never_exceed_capacity()
    {
        var (client, _) = await factory.SignUpAsync();
        var (id, path) = await client.PublishEventAsync(capacity: 5);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => factory.NewClient().RegisterAsync(path, $"rush{i}@example.test")));

        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode));
        var counts = (await client.Get($"/api/events/{id}")).GetProperty("counts");
        Assert.Equal(5, counts.GetProperty("Registered").GetInt32());
        Assert.Equal(15, counts.GetProperty("Waitlisted").GetInt32());
    }

    [Fact]
    public async Task Cancelling_offers_the_place_to_the_first_waitlisted_who_can_claim_it()
    {
        var (client, _) = await factory.SignUpAsync();
        var org = await client.OrgIdAsync();
        var (id, path) = await client.PublishEventAsync(capacity: 1);
        var anonymous = factory.NewClient();
        foreach (var email in new[] { "one@example.test", "two@example.test", "three@example.test" })
            (await anonymous.RegisterAsync(path, email)).EnsureSuccessStatusCode();

        var confirmation = Assert.Single(await factory.EmailsAsync(org, EmailType.Confirmation));
        Assert.Contains("BEGIN:VCALENDAR", confirmation.Ics);
        Assert.Contains("/unsubscribe/", confirmation.Html);
        await anonymous.Post($"/api/public/cancel/{confirmation.LinkToken("cancel")}");

        var offer = Assert.Single(await factory.EmailsAsync(org, EmailType.WaitlistOffer));
        Assert.Equal("two@example.test", offer.ToEmail);
        // The offered place is held, so a newcomer cannot take it.
        var late = await anonymous.RegisterAsync(path, "four@example.test");
        Assert.True((await late.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("waitlisted").GetBoolean());

        // Unclaimed for over 24 hours: it moves on to the next person.
        await factory.InOrgAsync(org, async sp =>
        {
            await sp.GetRequiredService<Jobs>().ExpireOffersAsync(DateTimeOffset.UtcNow.AddHours(25));
            return 0;
        });
        var next = (await factory.EmailsAsync(org, EmailType.WaitlistOffer)).Last();
        Assert.Equal("three@example.test", next.ToEmail);
        await anonymous.Post($"/api/public/claim/{next.LinkToken("claim")}");

        var counts = (await client.Get($"/api/events/{id}")).GetProperty("counts");
        Assert.Equal(1, counts.GetProperty("Registered").GetInt32());
        var expired = await anonymous.PostAsync($"/api/public/claim/{offer.LinkToken("claim")}", null);
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
    }

    [Fact]
    public async Task Attendance_close_handoff_roi_and_dashboard_add_up()
    {
        var (client, _) = await factory.SignUpAsync();
        var org = await client.OrgIdAsync();
        var (id, _) = await client.PublishEventAsync(days: -0.1, pricePence: 19999);
        var me = (await client.Get("/api/auth/me")).Id();
        var people = new List<Guid>();
        foreach (var name in new[] { "a", "b", "c" })
            people.Add((await client.Post($"/api/events/{id}/registrations", new { email = $"{name}@example.test" })).Id());

        foreach (var reg in people.Take(2))
            await client.Patch($"/api/registrations/{reg}", new { status = "attended", paid = true });
        await client.Patch($"/api/registrations/{people[2]}", new { status = "noShow" });
        var warm = (await client.Get("/api/contacts?sort=score")).GetProperty("rows")[0];
        Assert.Equal(20, warm.GetProperty("warmthScore").GetInt32());

        // Raise the two attendees to Warm with stated interest.
        foreach (var row in (await client.Get("/api/contacts")).GetProperty("rows").EnumerateArray()
                     .Where(r => r.GetProperty("warmthScore").GetInt32() == 20))
            await client.Patch($"/api/contacts/{row.Id()}", new { interestedInHouse = true });

        var handoff = (await client.Post($"/api/events/{id}/close")).GetProperty("contacts");
        Assert.Equal(2, handoff.GetArrayLength());
        var deals = handoff.EnumerateArray().Select(c => new { contactId = c.GetProperty("contactId").GetGuid(), assigneeId = me, valuePence = 250000 }).ToList();
        await client.Post("/api/deals/bulk", new { sourceEventId = id, deals });

        var list = (await client.Get("/api/deals")).EnumerateArray().ToList();
        Assert.All(list, d => Assert.Equal("Difficult Conversations", d.GetProperty("sourceEvent").GetString()));
        await client.Patch($"/api/deals/{list[0].Id()}", new { stage = "won" });
        await client.Post($"/api/events/{id}/costs", new { label = "Venue", amountPence = 45050 });
        await client.Post($"/api/events/{id}/costs", new { label = "Catering", amountPence = 12000 });

        var roi = (await client.Get($"/api/events/{id}/roi")).GetProperty("roi");
        Assert.Equal(39998, roi.GetProperty("ticketRevenuePence").GetInt64());
        Assert.Equal(57050, roi.GetProperty("costsPence").GetInt64());
        Assert.Equal(250000, roi.GetProperty("wonPence").GetInt64());
        Assert.Equal(250000, roi.GetProperty("pipelinePence").GetInt64());
        Assert.Equal(39998 + 250000 - 57050, roi.GetProperty("netProfitPence").GetInt64());
        Assert.Equal(408.3m, roi.GetProperty("roiPercent").GetDecimal());
        Assert.Equal(2, (await factory.EmailsAsync(org, EmailType.ThankYou)).Count);
        Assert.Single(await factory.EmailsAsync(org, EmailType.DealAssigned));

        var dashboard = await client.Get("/api/dashboard");
        Assert.Equal(250000, dashboard.GetProperty("wonPence").GetInt64());
        var feed = dashboard.GetProperty("activity").EnumerateArray()
            .Select(a => a.GetProperty("description").GetString()!).ToList();
        Assert.NotEmpty(feed);
        Assert.DoesNotContain(feed, d => d.StartsWith("Warmth score") || d.StartsWith("Email queued"));

        var workbook = await client.GetByteArrayAsync("/api/export/reports?format=xlsx");
        using var book = new XLWorkbook(new MemoryStream(workbook));
        Assert.Equal("dd/mm/yyyy", book.Worksheet(1).Cell(2, 2).Style.DateFormat.Format);
    }

    [Fact]
    public async Task No_show_recovery_waits_two_hours_follows_up_once_and_rebooks_in_one_click()
    {
        var (client, _) = await factory.SignUpAsync();
        var org = await client.OrgIdAsync();
        var (past, _) = await client.PublishEventAsync("Manager Essentials", days: -0.1, extra: new { noShowRecovery = true });
        var (next, _) = await client.PublishEventAsync("Manager Essentials", days: 30);
        var reg = (await client.Post($"/api/events/{past}/registrations", new { email = "missed@example.test", firstName = "Mo" })).Id();
        await client.Patch($"/api/registrations/{reg}", new { status = "noShow" });
        var end = (await client.Get($"/api/events/{past}")).GetProperty("endAt").GetDateTimeOffset();

        async Task RunAt(DateTimeOffset now) => await factory.InOrgAsync(org, async sp =>
        {
            await sp.GetRequiredService<Jobs>().NoShowsAsync(now);
            return 0;
        });
        await RunAt(end.AddMinutes(90));
        Assert.Empty(await factory.EmailsAsync(org, EmailType.NoShow));
        await RunAt(end.AddMinutes(125));
        await RunAt(end.AddMinutes(130));
        var email = Assert.Single(await factory.EmailsAsync(org, EmailType.NoShow));
        await RunAt(DateTimeOffset.UtcNow.AddDays(4));
        await RunAt(DateTimeOffset.UtcNow.AddDays(5));
        Assert.Single(await factory.EmailsAsync(org, EmailType.NoShowFollowUp));

        await factory.NewClient().Post($"/api/public/rebook/{email.LinkToken("rebook")}");

        var rows = (await client.Get($"/api/events/{next}/registrations")).GetProperty("rows");
        Assert.Equal("Mo", Assert.Single(rows.EnumerateArray()).GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task Campaign_preview_matches_the_send_and_skips_the_booked_and_unsubscribed()
    {
        var (client, _) = await factory.SignUpAsync();
        var org = await client.OrgIdAsync();
        await ImportAsync(client, "list.csv", "Email,Tags\na@example.test,leads\nb@example.test,leads\nc@example.test,leads\n"u8.ToArray());
        var (id, _) = await client.PublishEventAsync();
        await client.Post($"/api/events/{id}/registrations", new { email = "a@example.test" });
        var token = await factory.InOrgAsync(org, sp => sp.GetRequiredService<AppDbContext>().Contacts
            .Where(c => c.Email == "b@example.test").Select(c => c.UnsubscribeToken).SingleAsync());
        await factory.NewClient().Post($"/api/public/unsubscribe/{token}");

        var preview = await client.Post("/api/campaigns/segment-preview", new { tag = "leads", notRegisteredEventId = id });
        var campaign = (await client.Post("/api/campaigns", new
        {
            name = "Invite", eventId = id, segment = new { tag = "leads" }, subject = "Join {{event_title}}",
            body = "Hi {{first_name}} <script>", smartTiming = true,
        })).Id();
        var sent = await client.Post($"/api/campaigns/{campaign}/send");

        Assert.Equal(1, preview.GetProperty("count").GetInt32());
        Assert.Equal(1, sent.GetProperty("queued").GetInt32());
        var email = Assert.Single(await factory.EmailsAsync(org, EmailType.Invite));
        Assert.DoesNotContain("<script>", email.Html);
        Assert.Equal(DayOfWeek.Tuesday, UkTime.ToLocal(email.ScheduledAt).DayOfWeek);
        Assert.Equal(10, UkTime.ToLocal(email.ScheduledAt).Hour);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/campaigns/{campaign}/send", null)).StatusCode);
    }

    [Fact]
    public async Task Templates_publish_a_repeat_course_with_everything_copied()
    {
        var (client, _) = await factory.SignUpAsync();
        var (id, _) = await client.PublishEventAsync("Coaching Skills", capacity: 12, pricePence: 15000,
            extra: new { emails = new[] { new { type = "confirmation", subject = "Custom subject", body = "Body" } } });
        await client.Post($"/api/events/{id}/costs", new { label = "Trainer", amountPence = 1000 });
        var template = (await client.Post("/api/templates", new { eventId = id, name = "Coaching" })).Id();

        var copy = (await client.Post($"/api/templates/{template}/create-event", new { startLocal = Flow.Local(40), venue = "York" })).Id();

        var ev = await client.Get($"/api/events/{copy}");
        Assert.Equal("published", ev.GetProperty("status").GetString());
        Assert.Equal(12, ev.GetProperty("capacity").GetInt32());
        Assert.Equal("York", ev.GetProperty("venue").GetString());
        Assert.Equal(1000, (await client.Get($"/api/events/{copy}/roi")).GetProperty("roi").GetProperty("costsPence").GetInt64());
        var emails = await client.Get($"/api/email-templates?eventId={copy}");
        Assert.Contains(emails.EnumerateArray(), e => e.GetProperty("subject").GetString() == "Custom subject");
    }

    [Fact]
    public async Task Every_by_id_url_is_404_for_another_organisation()
    {
        var (a, _) = await factory.SignUpAsync();
        var (b, _) = await factory.SignUpAsync();
        var (eventId, _) = await b.PublishEventAsync(days: -0.1);
        var reg = (await b.Post($"/api/events/{eventId}/registrations", new { email = "private@example.test" })).Id();
        var contact = (await b.Get("/api/contacts")).GetProperty("rows")[0].Id();
        await b.Post($"/api/events/{eventId}/costs", new { label = "x", amountPence = 1 });
        var cost = (await b.Get($"/api/events/{eventId}/roi")).GetProperty("costs")[0].Id();
        var template = (await b.Post("/api/templates", new { eventId, name = "t" })).Id();
        await b.Post("/api/deals/bulk", new { deals = new[] { new { contactId = contact } } });
        var deal = (await b.Get("/api/deals"))[0].Id();
        var campaign = (await b.Post("/api/campaigns", new { name = "c", eventId, subject = "s", body = "b" })).Id();

        var date = new { startLocal = Flow.Local(5), venue = "x" };
        (HttpMethod, string, object?)[] attempts =
        [
            (HttpMethod.Get, $"/api/events/{eventId}", null),
            (HttpMethod.Patch, $"/api/events/{eventId}", new { title = "mine" }),
            (HttpMethod.Post, $"/api/events/{eventId}/publish", null),
            (HttpMethod.Post, $"/api/events/{eventId}/close", null),
            (HttpMethod.Post, $"/api/events/{eventId}/duplicate", date),
            (HttpMethod.Get, $"/api/events/{eventId}/roi", null),
            (HttpMethod.Post, $"/api/events/{eventId}/costs", new { label = "y", amountPence = 1 }),
            (HttpMethod.Delete, $"/api/costs/{cost}", null),
            (HttpMethod.Get, $"/api/events/{eventId}/registrations", null),
            (HttpMethod.Post, $"/api/events/{eventId}/registrations", new { email = "z@example.test" }),
            (HttpMethod.Patch, $"/api/registrations/{reg}", new { status = "attended" }),
            (HttpMethod.Delete, $"/api/registrations/{reg}", null),
            (HttpMethod.Get, $"/api/contacts/{contact}", null),
            (HttpMethod.Patch, $"/api/contacts/{contact}", new { firstName = "x" }),
            (HttpMethod.Get, $"/api/contacts/{contact}/timeline", null),
            (HttpMethod.Post, $"/api/contacts/{contact}/notes", new { text = "x" }),
            (HttpMethod.Post, $"/api/templates/{template}/create-event", date),
            (HttpMethod.Delete, $"/api/templates/{template}", null),
            (HttpMethod.Post, "/api/deals/bulk", new { deals = new[] { new { contactId = contact } } }),
            (HttpMethod.Patch, $"/api/deals/{deal}", new { stage = "won" }),
            (HttpMethod.Post, $"/api/campaigns/{campaign}/send", null),
            (HttpMethod.Get, $"/api/email-templates?eventId={eventId}", null),
            (HttpMethod.Get, $"/api/export/attendees?eventId={eventId}", null),
            (HttpMethod.Get, $"/api/export/contacts?eventId={eventId}", null),
        ];
        foreach (var (method, url, body) in attempts)
        {
            var response = await a.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) });
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {url} gave {(int)response.StatusCode}");
        }
        Assert.Empty((await a.Get("/api/contacts")).GetProperty("rows").EnumerateArray());
        Assert.Empty((await a.Get("/api/deals")).EnumerateArray());
        Assert.DoesNotContain("private@", await a.GetStringAsync("/api/export/contacts"));
    }

    [Fact]
    public async Task Invite_and_password_reset_links_work_once()
    {
        var (admin, account) = await factory.SignUpAsync();
        var link = (await admin.Post("/api/team/invite", new { email = $"new-{account.Email}", name = "Nia", role = "staff" }))
            .GetProperty("link").GetString()!;
        var token = link[(link.LastIndexOf('/') + 1)..];
        var staff = factory.NewClient();

        await staff.Post($"/api/auth/token/{token}", new { password = "another-long-password" });

        Assert.Equal("staff", (await staff.Get("/api/auth/me")).GetProperty("role").GetString());
        var forbidden = await staff.PostAsJsonAsync("/api/team/invite", new { email = "x@example.test", name = "X" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var reused = await factory.NewClient().PostAsJsonAsync($"/api/auth/token/{token}", new { password = "another-long-password" });
        Assert.Equal(HttpStatusCode.NotFound, reused.StatusCode);

        var org = await admin.OrgIdAsync();
        await factory.NewClient().Post("/api/auth/forgot", new { email = account.Email });
        var reset = Assert.Single(await factory.EmailsAsync(org, EmailType.PasswordReset)).LinkToken("reset");
        await factory.NewClient().Post($"/api/auth/token/{reset}", new { password = "a-brand-new-password" });
        // The old session ends when the password changes.
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/auth/me")).StatusCode);
    }

    private sealed class FakeSender(bool fail) : IEmailSender
    {
        public List<string> Sent { get; } = [];
        public Task<string?> SendAsync(EmailSend email, string fromName, CancellationToken ct)
        {
            if (fail) throw new HttpRequestException("provider down");
            Sent.Add(email.ToEmail);
            return Task.FromResult<string?>("provider-1");
        }
    }

    [Fact]
    public async Task The_worker_claims_queued_email_sends_it_once_and_retries_failures()
    {
        var (client, _) = await factory.SignUpAsync();
        var org = await client.OrgIdAsync();
        var (_, path) = await client.PublishEventAsync();
        (await factory.NewClient().RegisterAsync(path, "send-me@example.test")).EnsureSuccessStatusCode();
        var queued = Assert.Single(await factory.EmailsAsync(org, EmailType.Confirmation));

        async Task<List<(Guid Id, Guid OrgId)>> RunAsync(FakeSender sender) => await factory.InOrgAsync(org, async sp =>
        {
            var dispatcher = new Dispatcher(sp.GetRequiredService<AppDbContext>(), sender,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Dispatcher>.Instance);
            var due = await dispatcher.ClaimAsync(1000);
            foreach (var item in due.Where(d => d.OrgId == org)) await dispatcher.SendAsync(item.Id);
            return due;
        });

        Assert.Contains((queued.Id, org), await RunAsync(new FakeSender(fail: true)));
        var failed = Assert.Single(await factory.EmailsAsync(org, EmailType.Confirmation));
        Assert.Null(failed.SentAt);
        Assert.True(failed.ScheduledAt > DateTimeOffset.UtcNow);

        await factory.InOrgAsync(org, sp => sp.GetRequiredService<AppDbContext>().EmailSends
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.ScheduledAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        var sender = new FakeSender(fail: false);
        await RunAsync(sender);
        await RunAsync(sender);

        Assert.Equal(["send-me@example.test"], sender.Sent);
        var sent = Assert.Single(await factory.EmailsAsync(org, EmailType.Confirmation));
        Assert.NotNull(sent.SentAt);
        Assert.Equal("provider-1", sent.ProviderId);
    }

    [Theory]
    [InlineData(1, 1, 0, false, 0, 0, 20)]
    [InlineData(2, 2, 2, true, 0, 0, 90)]
    [InlineData(1, 1, 0, false, 1, 0, 10)]
    [InlineData(2, 2, 0, false, 0, 120, 35)]
    [InlineData(9, 9, 0, true, 0, 0, 100)]
    public void Warmth_points_follow_the_specification(
        int attended, int bookings, int clicks, bool inHouse, int noShows, int idle, int expected) =>
        Assert.Equal(expected, Scoring.Score(new ScoreInput(attended, bookings, clicks, inHouse, noShows, idle)));

    [Fact]
    public void Webhook_signatures_are_checked()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var signature = "v1," + Convert.ToBase64String(System.Security.Cryptography.HMACSHA256.HashData(
            new byte[32], Encoding.UTF8.GetBytes("msg.1800000000.{}")));

        Assert.True(PublicEndpoints.ValidSignature("whsec_" + key, "msg", "1800000000", "{}", signature, now));
        Assert.False(PublicEndpoints.ValidSignature("whsec_" + key, "msg", "1800000000", "{ }", signature, now));
        Assert.False(PublicEndpoints.ValidSignature("whsec_" + key, "msg", "1800000000", "{}", signature, now.AddHours(1)));
    }
}
