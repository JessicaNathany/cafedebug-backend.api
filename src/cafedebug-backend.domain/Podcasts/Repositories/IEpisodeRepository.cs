using cafedebug_backend.domain.Shared;
using cafedebug_backend.domain.Shared.Repositories;

namespace cafedebug_backend.domain.Podcasts.Repositories;

public sealed record EpisodeWithGuests(Episode Episode, IReadOnlyList<Guest> Guests);

public interface IEpisodeRepository : IBaseRepository<Episode>
{
    Task<Result> SaveEditAsync(Episode episode);
    Task<Result> RemoveEpisodeAsync(Episode episode);
    Task<ILookup<int, Guest>> GetPanelsAsync(int[] episodeIds, CancellationToken cancellationToken = default);
    Task<Result<Episode>> SavePanelAsync(int? id, int[] guestIds, Func<Task<Result<Episode>>> prepare);

    Task<IEnumerable<Episode>> GetLastThreeEpisodes();

    Task<IPagedResult<Episode>> GetPageList(string? term = null, int page = 1, int pageSize = 10, string? sortBy = null,
        bool descending = false, int? guestId = null, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<EpisodeWithGuests> Items, int TotalCount, DateTime? NextReleaseUtc)> GetPublicEpisodesAsync(
        string? category = null,
        string? search = null,
        int page = 1,
        int pageSize = 6,
        string? sortBy = null,
        bool descending = true,
        int? guestId = null,
        CancellationToken cancellationToken = default);

    Task<Episode?> GetPublicByIdAsync(int id, CancellationToken cancellationToken = default);

    Task<EpisodeWithGuests?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
}
