using Crm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crm.Infrastructure.Persistence.Configurations;

public sealed class ActivityProcessingStateConfiguration : IEntityTypeConfiguration<ActivityProcessingState>
{
    public void Configure(EntityTypeBuilder<ActivityProcessingState> entity)
    {
        entity.ToTable("crmActivityProcessingState");
        entity.HasKey(x => new { x.TenantId, x.ActivityId, x.Kind });
        entity.Property(x => x.Kind).HasMaxLength(32);
        entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
    }
}
