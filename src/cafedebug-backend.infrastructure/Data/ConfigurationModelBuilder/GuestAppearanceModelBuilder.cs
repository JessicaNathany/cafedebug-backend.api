using cafedebug_backend.domain.Podcasts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace cafedebug_backend.infrastructure.Data.ConfigurationModelBuilder;

public sealed class GuestAppearanceModelBuilder : IEntityTypeConfiguration<GuestAppearance>
{
    public void Configure(EntityTypeBuilder<GuestAppearance> builder)
    {
        builder.ToTable("EpisodeGuest");
        builder.HasKey(a => new { a.EpisodeId, a.GuestId });
        builder.Property(a => a.EpisodeId).HasColumnType("int unsigned");
        builder.HasIndex(a => new { a.EpisodeId, a.DisplayOrder }).IsUnique();
        builder.HasIndex(a => new { a.GuestId, a.EpisodeId });
        builder.HasOne<Episode>().WithMany(e => e.Appearances).HasForeignKey(a => a.EpisodeId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Guest>().WithMany().HasForeignKey(a => a.GuestId).OnDelete(DeleteBehavior.Restrict);
    }
}
