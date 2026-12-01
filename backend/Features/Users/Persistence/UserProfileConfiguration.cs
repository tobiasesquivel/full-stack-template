using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TemplateApp.Features.Users.Domain;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Shared.Architecture;

namespace TemplateApp.Features.Users.Persistence;

[DuneExemption(DuneCheck.ConcurrencyToken, "Pendiente del template: PUT /users/me edita el perfil sin versión. Darle versión cambia el contrato HTTP de Users (backend, frontend y tests) y va en su propio paso.")]
internal sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.HasKey(u => u.AuthId);
        builder.ErasedWithOwner(u => u.AuthId);

        builder.Ignore(u => u.DomainEvents);

        builder.Property(u => u.AuthId)
            .HasMaxLength(450)
            .IsRequired();

        builder.Property(u => u.DisplayName)
            .HasMaxLength(UserProfile.DisplayNameMaxLength)
            .IsRequired();

        builder.Property(u => u.Timezone)
            .HasMaxLength(100)
            .IsRequired()
            .HasDefaultValue("UTC");

        builder.Property(u => u.ClosureStatus)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue(AccountClosureStatus.None);

        builder.Property(u => u.ClosureReason)
            .HasMaxLength(100);

        builder.ToTable("UserProfiles");
    }
}
