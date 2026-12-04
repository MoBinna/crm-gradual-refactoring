using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure.Persistence.Configurations;

public sealed class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> entity)
    {
        entity.ToTable("crmActivity");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Title).HasMaxLength(500).IsRequired();
        entity.Property(x => x.RequestKey).HasMaxLength(128);
        entity.HasIndex(x => new { x.TenantId, x.RequestKey }).IsUnique()
            .HasFilter("[RequestKey] IS NOT NULL");
    }
}
