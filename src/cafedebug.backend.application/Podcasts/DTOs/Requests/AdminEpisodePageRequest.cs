using cafedebug.backend.application.Common.Pagination;

namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

public sealed record AdminEpisodePageRequest : PageRequest
{
    public int? GuestId { get; init; }
}
