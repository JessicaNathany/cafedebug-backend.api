using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.infrastructure.Data.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace cafedebug_backend.infrastructure.Data.Repositories;

public class EpisodeRepository(CafedebugContext context, TimeProvider timeProvider) : BaseRepository<Episode>(context), IEpisodeRepository
{
    private readonly CafedebugContext _context = context;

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
        bool descending = false, CancellationToken cancellationToken = default)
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

    public async Task<Episode?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        return await PublicEpisodesQuery().FirstOrDefaultAsync(e => e.Slug == slug, cancellationToken);
    }

    private IQueryable<Episode> PublicEpisodesQuery()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return _context.Episodes
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => (e.Status == EpisodeStatus.Published || e.Status == EpisodeStatus.Scheduled) &&
                        e.PublishedAt <= now);
    }

    public async Task<(IReadOnlyList<Episode> Items, int TotalCount)> GetPublicEpisodesAsync(
        string? category = null,
        string? search = null,
        int page = 1,
        int pageSize = 6,
        string? sortBy = null,
        bool descending = true,
        CancellationToken cancellationToken = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 6;
        if (pageSize > 50) pageSize = 50;

        var query = PublicEpisodesQuery();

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
                (e.Guest != null && EF.Functions.Like(EF.Functions.Collate(e.Guest.Name, collation), pattern, escape)) ||
                EF.Functions.Like(EF.Functions.Collate(e.Category.Name, collation), pattern, escape));
        }

        var offset = (page - 1L) * pageSize;
        if (offset > int.MaxValue)
            return ([], await query.CountAsync(cancellationToken));

        var ordered = sortBy?.Trim().ToLowerInvariant() switch
        {
            "number" => descending ? query.OrderByDescending(e => e.Number) : query.OrderBy(e => e.Number),
            "title" => descending ? query.OrderByDescending(e => e.Title).ThenByDescending(e => e.Number) : query.OrderBy(e => e.Title).ThenByDescending(e => e.Number),
            _ => descending ? query.OrderByDescending(e => e.PublishedAt).ThenByDescending(e => e.Number) : query.OrderBy(e => e.PublishedAt).ThenByDescending(e => e.Number)
        };

        var items = await ordered.ThenByDescending(e => e.Id).Skip((int)offset).Take(pageSize).ToListAsync(cancellationToken);
        var totalCount = page == 1 && items.Count < pageSize ? items.Count : await query.CountAsync(cancellationToken);

        return (items, totalCount);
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