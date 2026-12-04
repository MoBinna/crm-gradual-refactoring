using Crm.Domain;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure.Data;

public sealed class CrmDbContext(DbContextOptions<CrmDbContext> options) : DbContext(options)
{
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ActivityProcessingState> ProcessingStates => Set<ActivityProcessingState>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<ProcessingControl>(entity =>
        {
            entity.ToTable("crmProcessingControl");
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Owner).HasMaxLength(16).IsRequired();
        });
        model.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
        model.AddInboxStateEntity();
        model.AddOutboxMessageEntity();
        model.AddOutboxStateEntity();
    }
}
