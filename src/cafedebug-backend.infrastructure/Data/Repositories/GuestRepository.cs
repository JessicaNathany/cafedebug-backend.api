using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.infrastructure.Data.Pagination;
using Microsoft.EntityFrameworkCore;

namespace cafedebug_backend.infrastructure.Data.Repositories;

public sealed class GuestRepository(CafedebugContext db, TimeProvider clock) : IGuestRepository
{
    public Task<Guest?> GetByIdAsync(int id) => db.Guests.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id);

    public async Task<IPagedResult<Guest>> FindAsync(string? search, bool? retired, int page, int pageSize, bool descending)
    {
        var query = db.Guests.AsNoTracking();
        if (retired.HasValue)
            query = query.Where(g => g.IsRetired == retired.Value);

        var term = search?.Trim();
        if (!db.Database.IsRelational())
        {
            var rows = (await query.ToListAsync()).Where(g => string.IsNullOrEmpty(term) ||
                Guest.NormalizeName(g.Name).Contains(Guest.NormalizeName(term)));
            var sorted = descending ? rows.OrderByDescending(g => Guest.NormalizeName(g.Name))
                : rows.OrderBy(g => Guest.NormalizeName(g.Name));
            return new PagedList<Guest>(sorted.ThenBy(g => g.Id).AsQueryable(), page, pageSize, "name", descending);
        }

        if (!string.IsNullOrEmpty(term))
            query = query.Where(g => g.Name.Contains(term));
        var ordered = descending ? query.OrderByDescending(g => g.Name) : query.OrderBy(g => g.Name);
        return await PagedList<Guest>.CreateAsync(ordered.ThenBy(g => g.Id), page, pageSize, "name", descending);
    }

    public Task<Result<Guest>> CreateAsync(Guest guest, int[]? confirmedDuplicateIds) => WriteAsync(async () =>
    {
        var profiles = await db.Guests.AsNoTracking().ToListAsync();
        if (guest.ReviewMatches(profiles, confirmedDuplicateIds) is { } review)
            return Result.Failure<Guest>(review);

        db.Guests.Add(guest);
        await db.SaveChangesAsync();
        return guest;
    });

    public Task<Result<Guest>> UpdateAsync(Guest original, Guest proposed, int[]? confirmedDuplicateIds)
    {
        var reviewIdentity = original.Name != proposed.Name || original.GitHubUrl != proposed.GitHubUrl ||
                             original.LinkedInUrl != proposed.LinkedInUrl || confirmedDuplicateIds != null;
        return WriteAsync(async () =>
        {
            var current = await LoadForWriteAsync(original.Id);
            if (current == null)
                return Result.Failure<Guest>(GuestError.NotFound(original.Id));
            if (current.Version != original.Version)
                return Result.Failure<Guest>(GuestError.VersionConflict(current.Version));

            if (reviewIdentity)
            {
                var profiles = await db.Guests.AsNoTracking().ToListAsync();
                if (proposed.ReviewMatches(profiles, confirmedDuplicateIds, current) is { } review)
                    return Result.Failure<Guest>(review);
            }

            current.CorrectProfile(proposed.Profile(), clock);
            if (current.Version != original.Version)
                await db.SaveChangesAsync();
            return current;
        }, reviewIdentity);
    }

    public Task<Result<Guest>> DeleteAsync(int id, long version) => WriteAsync(async () =>
    {
        var guest = await LoadForWriteAsync(id);
        if (guest == null)
            return Result.Failure<Guest>(GuestError.NotFound(id));
        if (guest.Version != version)
            return Result.Failure<Guest>(GuestError.VersionConflict(guest.Version));

        var count = await db.EpisodeGuests.CountAsync(a => a.GuestId == id);
        if (count > 0)
            return Result.Failure<Guest>(new GuestHasAppearancesError(count));
        db.Guests.Remove(guest);
        await db.SaveChangesAsync();
        return guest;
    });

    public Task<Result<Guest>> ChangeStatusAsync(int id, long version, bool retired) => WriteAsync(async () =>
    {
        var guest = await LoadForWriteAsync(id);
        if (guest == null)
            return Result.Failure<Guest>(GuestError.NotFound(id));
        if (guest.Version != version)
            return Result.Failure<Guest>(GuestError.VersionConflict(guest.Version));

        guest.ChangeRetirement(retired, clock);
        if (guest.Version != version)
            await db.SaveChangesAsync();
        return guest;
    }, reviewIdentity: false);

    private async Task<Guest?> LoadForWriteAsync(int id)
    {
        if (!db.Database.IsRelational())
            return await db.Guests.SingleOrDefaultAsync(g => g.Id == id);

        var rows = await db.Guests.FromSqlInterpolated($"SELECT * FROM Guest WHERE Id = {id} FOR UPDATE").ToListAsync();
        return rows.SingleOrDefault();
    }

    private async Task<Result<Guest>> WriteAsync(Func<Task<Result<Guest>>> write, bool reviewIdentity = true)
    {
        if (!db.Database.IsRelational())
            return await write();

        Result<Guest>? committed = null;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // A transient failure while releasing the lock must not replay a confirmed commit.
            if (committed != null)
                return committed;

            await db.Database.OpenConnectionAsync();
            try
            {
                // A named lock also protects the first insertion into an empty catalog.
                if (reviewIdentity && await db.Database.SqlQueryRaw<int>(
                        "SELECT GET_LOCK('cafedebug.guest.identity', 5) AS Value").SingleAsync() != 1)
                    throw new TimeoutException("Guest profile review is busy. Retry the request.");

                try
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
                    var result = await write();
                    if (result.IsFailure)
                        return result;
                    try
                    {
                        await transaction.CommitAsync();
                        committed = result;
                    }
                    catch (Exception ex)
                    {
                        // A lost acknowledgement must never cause a second insert.
                        throw new InvalidOperationException("Guest commit outcome is unknown. Reload before retrying.", ex);
                    }
                    return result;
                }
                finally
                {
                    db.ChangeTracker.Clear();
                    if (reviewIdentity)
                        await db.Database.ExecuteSqlRawAsync("DO RELEASE_LOCK('cafedebug.guest.identity')");
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        });
    }
}
