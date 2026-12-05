using System.Text.Json;
using cafedebug_backend.domain.Podcasts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace cafedebug_backend.infrastructure.Data.ConfigurationModelBuilder;

public class EpisodeModelBuilder : IEntityTypeConfiguration<Episode>
{
    public void Configure(EntityTypeBuilder<Episode> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Title)
            .IsRequired()
            .HasColumnType("varchar(250)");

        builder.Property(e => e.Description)
            .IsRequired()
            .HasColumnType("mediumtext");

        builder.Property(e => e.ShortDescription)
            .IsRequired()
            .HasColumnType("varchar(500)");

        builder.Property(e => e.Url)
            .IsRequired()
            .HasColumnType("varchar(2000)");

        builder.Property(e => e.ImageUrl)
            .IsRequired()
            .HasColumnType("varchar(2000)");

        builder.Property(e => e.Tags)
            .HasColumnType("json")
            .HasConversion(
                tags => JsonSerializer.Serialize(tags, (JsonSerializerOptions)null),
                tags => JsonSerializer.Deserialize<List<string>>(tags, (JsonSerializerOptions)null).AsReadOnly()
            );

        builder.Property(e => e.PublishedAt)
            .IsRequired()
            .HasColumnType("datetime");

        builder.Property(e => e.CreatedAt)
            .IsRequired()
            .HasColumnType("datetime");

        builder.Property(e => e.UpdatedAt)
            .HasColumnType("datetime");

        builder.Property(e => e.Status)
            .HasConversion(
                status => status.Value,
                value => value
            )
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.Number)
            .HasColumnType("int");

        builder.Property(e => e.CategoryId)
            .HasColumnType("int");

        builder.Property(e => e.Views)
            .HasColumnType("bigint")
            .HasColumnName("View");

        builder.Property(e => e.Likes)
            .HasColumnType("bigint")
            .HasColumnName("Like");

        builder.Property(e => e.Slug)
            .IsRequired()
            .HasColumnType("varchar(150)");

        builder.HasIndex(e => e.Slug)
            .IsUnique()
            .HasDatabaseName("IX_Episode_Slug");

        builder.Property(e => e.AudioUrl)
            .IsRequired()
            .HasColumnType("varchar(2000)");

        builder.Property(e => e.DurationSeconds)
            .IsRequired()
            .HasColumnType("int");

        builder.OwnsOne(e => e.Guest, guestBuilder =>
        {
            guestBuilder.Property(g => g.Name)
                .HasColumnName("GuestName")
                .HasColumnType("varchar(150)");

            guestBuilder.Property(g => g.AvatarUrl)
                .HasColumnName("GuestAvatarUrl")
                .HasColumnType("varchar(2000)");
        });

        builder.HasIndex(e => new { e.Status, e.PublishedAt, e.Number })
            .HasDatabaseName("IX_Episode_Status_PublishedAt_Number");

        builder.HasOne( e => e.Category)
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.ClientSetNull);

        builder.ToTable("Episode", table =>
            table.HasCheckConstraint("CK_Episode_DurationSeconds_Positive", "DurationSeconds > 0"));
    }
}