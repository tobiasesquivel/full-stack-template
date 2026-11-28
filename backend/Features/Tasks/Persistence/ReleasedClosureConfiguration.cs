using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TemplateApp.Features.Tasks.Domain;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Features.Tasks.Persistence;

internal sealed class ReleasedClosureConfiguration : IEntityTypeConfiguration<ReleasedClosure>
{
    public void Configure(EntityTypeBuilder<ReleasedClosure> builder)
    {
        builder.HasKey(c => c.ClosureId);

        builder.Property(c => c.ClosureId)
            .ValueGeneratedNever();

        builder.Property(c => c.OwnerId)
            .HasMaxLength(450)
            .IsRequired();

        builder.Property(c => c.ReleasedAt)
            .IsRequired();

        builder.HasIndex(c => c.OwnerId);

        builder.ErasedWithOwner(c => c.OwnerId);

        builder.ToTable("ReleasedClosures");
    }
}
