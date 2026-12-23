using cafedebug_backend.domain.Podcasts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace cafedebug_backend.infrastructure.Data.ConfigurationModelBuilder;

public sealed class GuestModelBuilder : IEntityTypeConfiguration<Guest>
{
    public void Configure(EntityTypeBuilder<Guest> builder)
    {
        builder.ToTable("Guest");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Name).HasMaxLength(GuestProfile.TextLimit).IsRequired();
        builder.Property(g => g.JobTitle).HasMaxLength(GuestProfile.JobTitleLimit);
        builder.Property(g => g.Company).HasMaxLength(GuestProfile.TextLimit);
        builder.Property(g => g.ProfilePhotoUrl).HasMaxLength(GuestProfile.PhotoLimit);
        builder.Property(g => g.LinkedInUrl).HasMaxLength(GuestProfile.SocialLimit);
        builder.Property(g => g.GitHubUrl).HasMaxLength(GuestProfile.SocialLimit);
        builder.Property(g => g.ShortDescription).HasMaxLength(GuestProfile.DescriptionLimit);
        builder.Property(g => g.Version).IsConcurrencyToken();
    }
}
