using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Tests;

public class IsolationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed record Tenant(Guid? OrgId) : ITenantContext
    {
        public void Use(Guid orgId) => throw new NotSupportedException();
    }

    private AppDbContext DbFor(Guid? orgId)
    {
        var options = factory.Services.CreateScope().ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();
        return new AppDbContext(options, new Tenant(orgId));
    }

    private async Task<User> SeedUserAsync()
    {
        var (_, account) = await factory.SignUpAsync();
        await using var db = DbFor(null);
        return await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == account.Email);
    }

    [Fact]
    public async Task Team_and_organisation_show_only_the_callers_own()
    {
        var (clientA, a) = await factory.SignUpAsync();
        await factory.SignUpAsync();

        var team = await clientA.GetFromJsonAsync<JsonElement>("/api/team");
        var org = await clientA.GetFromJsonAsync<JsonElement>("/api/org");

        Assert.Equal(a.Email, Assert.Single(team.EnumerateArray()).GetProperty("email").GetString());
        Assert.Equal(a.Slug, org.GetProperty("slug").GetString());
    }

    [Fact]
    public async Task Another_organisations_row_cannot_be_read_by_id()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());
        await using var db = DbFor(a.OrgId);

        Assert.Null(await db.Users.SingleOrDefaultAsync(u => u.Id == b.Id));
        Assert.Null(await db.Users.FindAsync(b.Id));
    }

    [Fact]
    public async Task No_tenant_reads_nothing()
    {
        await SeedUserAsync();
        await using var db = DbFor(null);

        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.Organisations.ToListAsync());
    }

    [Fact]
    public async Task Writes_to_another_organisation_are_blocked()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());

        await using (var db = DbFor(a.OrgId))
        {
            db.Users.Add(new User { OrgId = b.OrgId, Email = "intruder@example.test", Name = "X" });
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = DbFor(a.OrgId))
        {
            db.Users.Remove(b);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = DbFor(a.OrgId))
        {
            db.Users.Attach(a);
            a.OrgId = b.OrgId;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task New_rows_are_stamped_with_the_current_organisation()
    {
        var a = await SeedUserAsync();
        await using var db = DbFor(a.OrgId);
        var user = new User { Email = $"{Guid.NewGuid():N}@example.test", Name = "New" };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        Assert.Equal(a.OrgId, user.OrgId);
    }

    [Fact]
    public void Every_table_with_an_org_id_is_protected()
    {
        using var db = DbFor(null);

        var unprotected = db.Model.GetEntityTypes()
            .Where(t => t.FindProperty("OrgId") is not null && !typeof(IOrgScoped).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType.Name);

        Assert.Empty(unprotected);
    }
}
