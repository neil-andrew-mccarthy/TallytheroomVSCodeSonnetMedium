using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core;
using TallyTheRoom.Data;

namespace TallyTheRoom.Worker;

internal static class Schema
{
    /// <summary>The API applies migrations, so wait for it on a fresh or newly upgraded database.</summary>
    public static async Task WaitAsync(IServiceScopeFactory scopes, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (!(await db.Database.GetPendingMigrationsAsync(ct)).Any()) return;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Database not up yet.
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
}

/// <summary>Sends queued email every few seconds.</summary>
public class EmailRunner(IServiceScopeFactory scopes, ILogger<EmailRunner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Schema.WaitAsync(scopes, ct);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                List<(Guid Id, Guid OrgId)> due;
                using (var scope = scopes.CreateScope())
                    due = await scope.ServiceProvider.GetRequiredService<Dispatcher>().ClaimAsync(ct: ct);
                foreach (var (id, orgId) in due)
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<ITenantContext>().Use(orgId);
                    await scope.ServiceProvider.GetRequiredService<Dispatcher>().SendAsync(id, ct);
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogError(e, "Sending email failed; will retry.");
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}

/// <summary>Reminders, no-show recovery, waitlist expiry, and nightly scoring after 02:00 UK time.</summary>
public class JobRunner(IServiceScopeFactory scopes, ILogger<JobRunner> logger) : BackgroundService
{
    // Held in memory, so a restart after 02:00 rescores once more, which is harmless.
    private DateOnly _scored;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Schema.WaitAsync(scopes, ct);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                List<Guid> orgs;
                using (var scope = scopes.CreateScope())
                    orgs = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                        .Organisations.IgnoreQueryFilters().Select(o => o.Id).ToListAsync(ct);
                var local = UkTime.ToLocal(DateTimeOffset.UtcNow);
                var nightly = local.Hour >= 2 && _scored != DateOnly.FromDateTime(local);
                foreach (var org in orgs)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        scope.ServiceProvider.GetRequiredService<ITenantContext>().Use(org);
                        var jobs = scope.ServiceProvider.GetRequiredService<Jobs>();
                        await jobs.RunFrequentAsync(DateTimeOffset.UtcNow, ct);
                        if (nightly) await jobs.NightlyAsync(ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        logger.LogError(e, "Scheduled jobs failed for organisation {Org}.", org);
                    }
                }
                if (nightly) _scored = DateOnly.FromDateTime(local);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogError(e, "Scheduled jobs failed; will retry.");
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
