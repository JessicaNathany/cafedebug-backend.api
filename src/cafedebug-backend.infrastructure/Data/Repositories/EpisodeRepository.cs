using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.infrastructure.Data.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace cafedebug_backend.infrastructure.Data.Repositories;

public class EpisodeRepository(CafedebugContext context, TimeProvider timeProvider) : BaseRepository<Episode>(context), IEpisodeRepository
{
    private readonly CafedebugContext _context = context;

    public async Task<ILookup<int, Guest>> GetPanelsAsync(int[] episodeIds, CancellationToken cancellationToken = default)
    {
        if (episodeIds.Length == 0)
            return Array.Empty<Guest>().ToLookup(g => g.Id);

        var credits = await (from a in _context.EpisodeGuests.AsNoTracking()
                             join guest in _context.Guests.AsNoTracking() on a.GuestId equals guest.Id
                             where episodeIds.Contains(a.EpisodeId)
                             orderby a.EpisodeId, a.DisplayOrder
                             select new { a.EpisodeId, Guest = guest }).ToListAsync(cancellationToken);
        return credits.ToLookup(a => a.EpisodeId, a => a.Guest);
    }

    public Task<Result<Episode>> SavePanelAsync(int? id, int[] guestIds, Func<Task<Result<Episode>>> prepare)
    {
        return _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _context.ChangeTracker.Clear();
            await using var transaction = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted)
                : null;
            try
            {
                var statuses = await GuestStatusesAsync(guestIds);
                if (transaction != null && id.HasValue)
                    await _context.Episodes.FromSqlInterpolated(
                        $"SELECT * FROM Episode WHERE Id = {id.Value} FOR UPDATE").ToListAsync();

                var result = await prepare();
                if (result.IsFailure)
                    return result;
                var episode = result.Value;
                if (id.HasValue)
                    await _context.Entry(episode).Collection(e => e.Appearances).LoadAsync();

                var previous = episode.Appearances.OrderBy(a => a.DisplayOrder).ToArray();
                if (!previous.Select(a => a.GuestId).SequenceEqual(guestIds))
                {
                    var validation = episode.ReplaceGuests(guestIds, statuses);
                    if (validation.IsFailure)
                        return Result.Failure<Episode>(validation.Error);

                    if (previous.Length > 0 && transaction != null)
                    {
                        // Remove the old positions before inserting swaps under the unique order constraint.
                        await _context.EpisodeGuests.Where(a => a.EpisodeId == episode.Id).ExecuteDeleteAsync();
                        foreach (var old in previous)
                            _context.Entry(old).State = EntityState.Detached;
                    }
                }
                if (!id.HasValue)
                    _context.Episodes.Add(episode);
                await _context.SaveChangesAsync();
                if (transaction != null)
                {
                    try
                    {
                        await transaction.CommitAsync();
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("Episode commit outcome is unknown. Reload before retrying.", ex);
                    }
                }
                return result;
            }
            finally
            {
                _context.ChangeTracker.Clear();
            }
        });
    }

    private async Task<Dictionary<int, bool>> GuestStatusesAsync(int[] ids)
    {
        if (!_context.Database.IsRelational())
            return await _context.Guests.Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.IsRetired);

        var statuses = new Dictionary<int, bool>();
        foreach (var id in ids.Distinct().Order())
        {
            var rows = await _context.Guests.FromSqlInterpolated($"SELECT * FROM Guest WHERE Id = {id} FOR UPDATE")
                .AsNoTracking().ToListAsync();
            if (rows.Count > 0)
                statuses[id] = rows[0].IsRetired;
        }
        return statuses;
    }

    public Task<Result> RemoveEpisodeAsync(Episode episode)
    {
        _context.Episodes.Remove(episode);
        return SaveEditAsync(episode);
    }

    public async Task<Result> SaveEditAsync(Episode episode)
    {
        try
        {
            // Keep EF's original version and write only changed fields on the tracked episode.
            await _context.SaveChangesAsync();
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            _context.ChangeTracker.Clear();
            var current = await _context.Episodes.AsNoTracking()
                .Where(e => e.Id == episode.Id)
                .Select(e => (long?)e.Version)
                .SingleOrDefaultAsync();
            return Result.Failure(current.HasValue
                ? EpisodeError.VersionConflict(current.Value)
                : EpisodeError.NotFound(episode.Id));
        }
    }

    public override async Task<Episode?> GetByIdAsync(int id) 
    {
        return await _context.Episodes
            .Include(e => e.Category)
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    public async Task<IEnumerable<Episode>> GetLastThreeEpisodes()
    {
        return await _context.Episodes.OrderByDescending(x => x.Number).Include(e => e.Category).Take(3).ToListAsync();
    }
    
    public async Task<IPagedResult<Episode>> GetPageList(string? term = null, int page = 1, int pageSize = 10, string? sortBy = null,
        bool descending = false, int? guestId = null, CancellationToken cancellationToken = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 10;
        if (pageSize > 100) pageSize = 100;

        IQueryable<Episode> query;

        if(!string.IsNullOrWhiteSpace(term))
        {
            query = SearchEpisodesQuery(term);
        }
        else
        {
          query = GetEpisodesQuery(sortBy, descending);
        }

        if (guestId.HasValue)
            query = query.Where(e => e.Appearances.Any(a => a.GuestId == guestId.Value));

        return await PagedList<Episode>.CreateAsync(query, page, pageSize, sortBy, descending, cancellationToken);
    }

    private IQueryable<Episode> GetEpisodesQuery(string? sortBy, bool descending)
    {
        var query = _context.Set<Episode>()
            .Include(e => e.Category) 
            .OrderByDescending(e=> e.Number)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(sortBy))
        {
            query = ApplySorting(query, sortBy, descending);
        }

        return query;
    }


    public async Task<Episode?> GetPublicByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return await PublicEpisodesQuery().FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
    }

    public Task<EpisodeWithGuests?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
        => ReadSnapshotAsync<EpisodeWithGuests?>(async () =>
        {
            var episode = await PublicEpisodesQuery().FirstOrDefaultAsync(e => e.Slug == slug, cancellationToken);
            if (episode == null)
                return null;
            var panels = await GetPanelsAsync([episode.Id], cancellationToken);
            return new EpisodeWithGuests(episode, panels[episode.Id].ToList());
        }, cancellationToken);

    private async Task<T> ReadSnapshotAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
            return await read();

        return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            await using var snapshot = await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.RepeatableRead, ct);
            var result = await read();
            await snapshot.CommitAsync(cancellationToken);
            return result;
        }, cancellationToken);
    }

    private IQueryable<Episode> PublicEpisodesQuery(DateTime? cutoff = null)
    {
        var now = cutoff ?? timeProvider.GetUtcNow().UtcDateTime;
        return _context.Episodes
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => (e.Status == EpisodeStatus.Published || e.Status == EpisodeStatus.Scheduled) &&
                        e.PublishedAt <= now);
    }

    public Task<(IReadOnlyList<EpisodeWithGuests> Items, int TotalCount, DateTime? NextReleaseUtc)> GetPublicEpisodesAsync(
        string? category = null,
        string? search = null,
        int page = 1,
        int pageSize = 6,
        string? sortBy = null,
        bool descending = true,
        int? guestId = null,
        CancellationToken cancellationToken = default)
        => ReadSnapshotAsync(() => ReadPublicPageAsync(category, search, page, pageSize, sortBy, descending, guestId,
            cancellationToken), cancellationToken);

    private async Task<(IReadOnlyList<EpisodeWithGuests> Items, int TotalCount, DateTime? NextReleaseUtc)> ReadPublicPageAsync(
        string? category, string? search, int page, int pageSize, string? sortBy, bool descending, int? guestId,
        CancellationToken cancellationToken)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 6;
        if (pageSize > 50) pageSize = 50;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var next = await _context.Episodes
            .Where(e => (e.Status == EpisodeStatus.Published || e.Status == EpisodeStatus.Scheduled) && e.PublishedAt > now)
            .MinAsync(e => (DateTime?)e.PublishedAt, cancellationToken);
        var query = PublicEpisodesQuery(now);
        if (guestId.HasValue)
            query = query.Where(e => e.Appearances.Any(a => a.GuestId == guestId.Value));

        if (!string.IsNullOrWhiteSpace(category))
        {
            var categoryKey = category.Trim().ToLowerInvariant();
            query = query.Where(e => e.Category.Key == categoryKey);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            const string collation = "utf8mb4_0900_ai_ci";
            const string escape = "!";
            var term = search.Trim().Replace("!", "!!").Replace("%", "!%").Replace("_", "!_");
            var pattern = $"%{term}%";
            query = query.Where(e =>
                EF.Functions.Like(EF.Functions.Collate(e.Title, collation), pattern, escape) ||
                EF.Functions.Like(EF.Functions.Collate(e.ShortDescription, collation), pattern, escape) ||
                e.Appearances.Any(a => _context.Guests.Any(g => g.Id == a.GuestId &&
                    EF.Functions.Like(EF.Functions.Collate(g.Name, collation), pattern, escape))) ||
                EF.Functions.Like(EF.Functions.Collate(e.Category.Name, collation), pattern, escape));
        }

        var offset = (page - 1L) * pageSize;
        if (offset > int.MaxValue)
            return ([], await query.CountAsync(cancellationToken), next);

        var ordered = sortBy?.Trim().ToLowerInvariant() switch
        {
            "number" => descending ? query.OrderByDescending(e => e.Number) : query.OrderBy(e => e.Number),
            "title" => descending ? query.OrderByDescending(e => e.Title).ThenByDescending(e => e.Number) : query.OrderBy(e => e.Title).ThenByDescending(e => e.Number),
            _ => descending ? query.OrderByDescending(e => e.PublishedAt).ThenByDescending(e => e.Number) : query.OrderBy(e => e.PublishedAt).ThenByDescending(e => e.Number)
        };

        var items = await ordered.ThenByDescending(e => e.Id).Skip((int)offset).Take(pageSize).ToListAsync(cancellationToken);
        var totalCount = page == 1 && items.Count < pageSize ? items.Count : await query.CountAsync(cancellationToken);

        var panels = await GetPanelsAsync(items.Select(e => e.Id).ToArray(), cancellationToken);
        return (items.Select(e => new EpisodeWithGuests(e, panels[e.Id].ToList())).ToList(), totalCount, next);
    }

    private IIncludableQueryable<Episode, Category> SearchEpisodesQuery(string term)
    {
        var normalizedSearchParam = term.Trim();

        var query =  _context.Episodes
            .FromSqlInterpolated($"""
                                  SELECT e.*
                                  FROM Episode e
                                  WHERE MATCH(e.Title, e.Description) AGAINST ({normalizedSearchParam} IN NATURAL LANGUAGE MODE)
                                  ORDER BY MATCH(e.Title, e.Description) AGAINST ({normalizedSearchParam} IN NATURAL LANGUAGE MODE) DESC,
                                           e.Number DESC
                                  """)
            .AsNoTracking()
            .Include(e => e.Category);

        return query;
    }
}
