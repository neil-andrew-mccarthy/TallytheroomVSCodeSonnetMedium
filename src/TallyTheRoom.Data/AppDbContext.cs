using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventCost> EventCosts => Set<EventCost>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<Registration> Registrations => Set<Registration>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<EmailSend> EmailSends => Set<EmailSend>();
    public DbSet<Deal> Deals => Set<Deal>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Import> Imports => Set<Import>();
    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    // Read by the query filters on every query. Null matches no rows, so a missing tenant fails closed.
    private Guid? CurrentOrgId => tenant.OrgId;

    /// <summary>For raw SQL, which the query filters do not reach.</summary>
    public Guid? CurrentOrg => tenant.OrgId;

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration) =>
        configuration.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Organisation>(e =>
        {
            e.Property(o => o.Name).HasMaxLength(120);
            e.Property(o => o.Slug).HasMaxLength(50);
            e.Property(o => o.BrandColour).HasMaxLength(7);
            e.Property(o => o.SenderName).HasMaxLength(120);
            e.HasIndex(o => o.Slug).IsUnique();
            e.HasQueryFilter(o => o.Id == CurrentOrgId);
        });

        model.Entity<User>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(254);
            e.Property(u => u.Name).HasMaxLength(120);
            e.HasIndex(u => u.Email).IsUnique();
            e.HasOne(u => u.Organisation).WithMany().HasForeignKey(u => u.OrgId);
        });

        model.Entity<Contact>(e =>
        {
            e.Property(c => c.Email).HasMaxLength(254);
            e.HasIndex(c => new { c.OrgId, c.Email }).IsUnique();
            e.HasIndex(c => c.UnsubscribeToken).IsUnique();
        });
        model.Entity<Event>().HasIndex(x => new { x.OrgId, x.Slug }).IsUnique();
        model.Entity<EventCost>().HasOne<Event>().WithMany().HasForeignKey(c => c.EventId);
        model.Entity<Registration>(e =>
        {
            e.HasIndex(r => new { r.EventId, r.ContactId }).IsUnique();
            e.HasIndex(r => r.CancelToken).IsUnique();
            e.HasOne(r => r.Event).WithMany().HasForeignKey(r => r.EventId);
            e.HasOne(r => r.Contact).WithMany().HasForeignKey(r => r.ContactId);
        });
        model.Entity<Deal>().HasOne(d => d.Contact).WithMany().HasForeignKey(d => d.ContactId);
        model.Entity<EmailSend>(e =>
        {
            e.HasIndex(x => new { x.SentAt, x.ScheduledAt });
            e.HasIndex(x => x.ProviderId);
        });
        model.Entity<Activity>().HasIndex(a => new { a.ContactId, a.CreatedAt });
        model.Entity<AccessToken>().HasIndex(t => t.TokenHash).IsUnique();

        foreach (var type in model.Model.GetEntityTypes().Select(t => t.ClrType)
                     .Where(t => typeof(IOrgScoped).IsAssignableFrom(t)).ToList())
        {
            // e => e.OrgId == CurrentOrgId
            var row = Expression.Parameter(type, "e");
            var body = Expression.Equal(
                Expression.Convert(Expression.Property(row, nameof(IOrgScoped.OrgId)), typeof(Guid?)),
                Expression.Property(Expression.Constant(this), nameof(CurrentOrgId)));
            model.Entity(type).HasQueryFilter(Expression.Lambda(body, row));
            model.Entity(type).HasIndex(nameof(IOrgScoped.OrgId));
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        GuardTenant();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>Stamps new rows with the current organisation and blocks writes to any other.</summary>
    private void GuardTenant()
    {
        foreach (var entry in ChangeTracker.Entries<IOrgScoped>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;

            var orgId = entry.Property(e => e.OrgId);
            if (entry.State == EntityState.Added)
            {
                // A new organisation's first rows are linked by navigation, so OrgId is filled by EF.
                if (orgId.CurrentValue == Guid.Empty && CurrentOrgId is { } current) orgId.CurrentValue = current;
            }
            else if (orgId.CurrentValue != orgId.OriginalValue)
            {
                throw new InvalidOperationException("A record cannot be moved to another organisation.");
            }

            if (CurrentOrgId is { } tenantId && orgId.CurrentValue != tenantId)
                throw new InvalidOperationException("Cross-organisation write blocked.");
        }
    }
}
