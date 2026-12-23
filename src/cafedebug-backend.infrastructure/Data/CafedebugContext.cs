using cafedebug_backend.domain.Accounts;
using cafedebug_backend.domain.Accounts.Tokens;
using cafedebug_backend.domain.Audience;
using cafedebug_backend.domain.Banners;
using cafedebug_backend.domain.Podcasts;
using Microsoft.EntityFrameworkCore;

namespace cafedebug_backend.infrastructure.Data;

/// <summary>
/// Represents the application's data context, used for interacting with the database.
/// </summary>
public class CafedebugContext(DbContextOptions<CafedebugContext> options) : DbContext(options)
{
    public DbSet<Banner> Banners { get; set; }
    public DbSet<Episode> Episodes { get; set; }
    public DbSet<Guest> Guests { get; set; }
    public DbSet<GuestAppearance> EpisodeGuests { get; set; }
    public DbSet<TeamMember> TeamMembers { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Contact> Contacts { get; set; }
    public DbSet<UserAdmin> Users { get; set; }
    public DbSet<RefreshTokens> RefreshTokens { get; set; }
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CafedebugContext).Assembly);

        foreach (var relationship in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            if (!relationship.IsOwnership && relationship.DeclaringEntityType.ClrType != typeof(GuestAppearance))
                relationship.DeleteBehavior = DeleteBehavior.ClientSetNull;
        }

        base.OnModelCreating(modelBuilder);
    }
}
