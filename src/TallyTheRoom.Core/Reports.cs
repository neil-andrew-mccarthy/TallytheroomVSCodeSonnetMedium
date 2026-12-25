using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public record EventRoi(
    Guid EventId, string Title, DateTimeOffset StartAt, int Capacity, int PaidCount,
    long TicketRevenuePence, long CostsPence, long NetProfitPence, long PipelinePence, long WonPence,
    decimal? RoiPercent, int Registered, int Attended, int Deals, int Won);

public class Reports(AppDbContext db)
{
    public async Task<List<EventRoi>> RoiAsync(IReadOnlyCollection<Event> events, CancellationToken ct = default)
    {
        var ids = events.Select(e => e.Id).ToList();
        var regs = (await db.Registrations.Where(r => ids.Contains(r.EventId))
            .Select(r => new { r.EventId, r.Status, r.Paid }).ToListAsync(ct)).ToLookup(r => r.EventId);
        var costs = await db.EventCosts.Where(c => ids.Contains(c.EventId)).GroupBy(c => c.EventId)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(c => (long)c.AmountPence), ct);
        var deals = (await db.Deals.Where(d => d.SourceEventId != null && ids.Contains(d.SourceEventId.Value))
            .Select(d => new { EventId = d.SourceEventId!.Value, d.Stage, d.ValuePence }).ToListAsync(ct))
            .ToLookup(d => d.EventId);

        return events.Select(e =>
        {
            var booked = regs[e.Id].Where(r => Registrations.Seated.Contains(r.Status)).ToList();
            // Money already marked paid counts even if the person later cancelled: refunds are recorded by unticking Paid.
            var paid = regs[e.Id].Count(r => r.Paid);
            var revenue = (long)paid * e.PricePence;
            var cost = costs.GetValueOrDefault(e.Id);
            var mine = deals[e.Id].ToList();
            var won = mine.Where(d => d.Stage == DealStage.Won).Sum(d => (long)d.ValuePence);
            var open = mine.Where(d => d.Stage is not (DealStage.Won or DealStage.Lost)).Sum(d => (long)d.ValuePence);
            var net = revenue + won - cost;
            return new EventRoi(e.Id, e.Title, e.StartAt, e.Capacity, paid, revenue, cost, net, open, won,
                cost == 0 ? null : Math.Round(net * 100m / cost, 1),
                booked.Count, booked.Count(r => r.Status == RegistrationStatus.Attended),
                mine.Count, mine.Count(d => d.Stage == DealStage.Won));
        }).ToList();
    }
}
