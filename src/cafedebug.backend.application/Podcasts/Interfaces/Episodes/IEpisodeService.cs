using cafedebug_backend.domain.Shared;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;

namespace cafedebug.backend.application.Podcasts.Interfaces.Episodes;

public interface IEpisodeService
{
    Task<Result<EpisodeResponse>> CreateAsync(EpisodeRequest request);
    Task<Result<EpisodeResponse>> UpdateAsync(int id, UpdateEpisodeRequest request);
    Task<Result> DeleteAsync(int id, long version);
    Task<Result<EpisodeResponse>> GetByIdAsync(int id);
    Task<Result<PagedResult<EpisodeResponse>>> GetAllAsync(AdminEpisodePageRequest request);
    Task<Result<PublicEpisodeListResponse>> GetPublicEpisodesAsync(PublicEpisodePageRequest request, CancellationToken cancellationToken = default);
    Task<Result<string>> GetPublicEpisodeSlugByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<PublicEpisodeDetailResponse>> GetPublicEpisodeBySlugAsync(string slug, CancellationToken cancellationToken = default);
}
