using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Endpoints;

public static class ReportEndpoints
{
    private static async Task<List<EventRoi>> RangeAsync(AppDbContext db, Reports reports, DateOnly? from, DateOnly? to)
    {
        var query = db.Events.AsNoTracking().Where(e => e.Status != EventStatus.Draft);
        if (from is { } f) { var start = UkTime.FromLocal(f.ToDateTime(TimeOnly.MinValue)); query = query.Where(e => e.StartAt >= start); }
        if (to is { } t) { var end = UkTime.FromLocal(t.AddDays(1).ToDateTime(TimeOnly.MinValue)); query = query.Where(e => e.StartAt < end); }
        return await reports.RoiAsync(await query.OrderBy(e => e.StartAt).ToListAsync());
    }

    private static decimal Pounds(long pence) => pence / 100m;

    public static void MapReportEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", async (AppDbContext db, Registrations registrations) =>
        {
            var now = DateTimeOffset.UtcNow;
            var local = UkTime.ToLocal(now);
            var monthStart = UkTime.FromLocal(new DateTime(local.Year, local.Month, 1));
            var upcoming = await db.Events.AsNoTracking()
                .Where(e => e.Status == EventStatus.Published && e.EndAt > now).OrderBy(e => e.StartAt).ToListAsync();
            var next = new List<object>();
            var (taken, capacity) = (0, 0);
            foreach (var e in upcoming)
            {
                var seats = await registrations.SeatsTakenAsync(e.Id);
                (taken, capacity) = (taken + seats, capacity + e.Capacity);
                if (next.Count < 5) next.Add(new { e.Id, e.Title, e.StartAt, e.Capacity, Taken = seats });
            }
            return new
            {
                UpcomingEvents = upcoming.Count,
                RegistrationsThisMonth = await db.Registrations.CountAsync(r => r.CreatedAt >= monthStart && r.Status != RegistrationStatus.Cancelled),
                FillRate = capacity == 0 ? 0 : (int)Math.Round(taken * 100d / capacity),
                HotLeads = await db.Contacts.CountAsync(c => c.WarmthStatus == WarmthStatus.Hot),
                PipelinePence = await db.Deals.Where(d => d.Stage != DealStage.Won && d.Stage != DealStage.Lost).SumAsync(d => (long)d.ValuePence),
                WonPence = await db.Deals.Where(d => d.Stage == DealStage.Won).SumAsync(d => (long)d.ValuePence),
                Events = next,
                // What people did, leaving out the automatic per-contact entries that each action also writes.
                Activity = await db.Activities
                    .Where(a => a.UserId != null && a.Type != "score" && a.Type != "email_queued"
                                && !(a.Type == "import" && a.ContactId != null)).OrderByDescending(a => a.CreatedAt).Take(25)
                    .Select(a => new
                    {
                        a.Id, a.Description, a.CreatedAt, a.ContactId, a.EventId,
                        By = db.Users.Where(u => u.Id == a.UserId).Select(u => u.Name).FirstOrDefault(),
                    }).ToListAsync(),
            };
        });

        api.MapGet("/reports/events", async (DateOnly? from, DateOnly? to, AppDbContext db, Reports reports) =>
            await RangeAsync(db, reports, from, to));

        api.MapGet("/export/{resource}", async (
            string resource, string? format, string? q, WarmthStatus? warmth, string? tag, Guid? eventId, string? sort,
            string? status, DateOnly? from, DateOnly? to, AppDbContext db, Reports reports) =>
        {
            if (format is not (null or "csv" or "xlsx")) throw new AppError("Choose csv or xlsx.");
            if (eventId is { } wanted && !await db.Events.AnyAsync(e => e.Id == wanted)) throw AppError.NotFound();
            string[] headers;
            List<object?[]> rows;
            switch (resource)
            {
                case "contacts":
                    headers = ["First name", "Last name", "Email", "Phone", "Company", "Job title", "Dietary needs", "Tags", "Warmth", "Score", "Last activity", "Unsubscribed"];
                    rows = (await ContactEndpoints.Filter(db, q, warmth, tag, eventId, sort).ToListAsync()).Select(c => new object?[]
                    {
                        c.FirstName, c.LastName, c.Email, c.Phone, c.Company, c.JobTitle, c.DietaryNeeds, string.Join("; ", c.Tags),
                        c.WarmthStatus.ToString(), c.WarmthScore, UkTime.ToLocal(c.LastActivityAt), c.UnsubscribedAt != null,
                    }).ToList();
                    break;
                case "attendees":
                {
                    var id = eventId ?? throw AppError.NotFound();
                    var questions = Json.Form((await db.Events.SingleAsync(e => e.Id == id)).FormFieldsJson).Questions;
                    var query = db.Registrations.AsNoTracking().Include(r => r.Contact).Where(r => r.EventId == id);
                    if (Enum.TryParse<RegistrationStatus>(status, true, out var s)) query = query.Where(r => r.Status == s);
                    headers = ["First name", "Last name", "Email", "Phone", "Company", "Job title", "Dietary needs", "Status", "Paid", "Registered",
                        .. questions.Select(x => x.Label)];
                    rows = (await query.OrderBy(r => r.CreatedAt).ToListAsync()).Select(r =>
                    {
                        var answers = Json.Answers(r.AnswersJson);
                        var c = r.Contact!;
                        return (object?[])[c.FirstName, c.LastName, c.Email, c.Phone, c.Company, c.JobTitle, c.DietaryNeeds,
                            r.Status.ToString(), r.Paid, UkTime.ToLocal(r.CreatedAt), .. questions.Select(x => answers.GetValueOrDefault(x.Id, ""))];
                    }).ToList();
                    break;
                }
                case "reports":
                    headers = ["Event", "Date", "Capacity", "Registered", "Attended", "Paid", "Ticket revenue (£)", "Costs (£)", "Net profit (£)",
                        "Open pipeline (£)", "Won (£)", "ROI %", "Deals", "Deals won"];
                    rows = (await RangeAsync(db, reports, from, to)).Select(r => new object?[]
                    {
                        r.Title, UkTime.ToLocal(r.StartAt), r.Capacity, r.Registered, r.Attended, r.PaidCount, Pounds(r.TicketRevenuePence),
                        Pounds(r.CostsPence), Pounds(r.NetProfitPence), Pounds(r.PipelinePence), Pounds(r.WonPence), r.RoiPercent, r.Deals, r.Won,
                    }).ToList();
                    break;
                default:
                    throw AppError.NotFound();
            }
            return format == "xlsx"
                ? Results.File(Exporter.Xlsx(headers, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{resource}.xlsx")
                : Results.File(Exporter.Csv(headers, rows), "text/csv; charset=utf-8", $"{resource}.csv");
        });
    }
}
