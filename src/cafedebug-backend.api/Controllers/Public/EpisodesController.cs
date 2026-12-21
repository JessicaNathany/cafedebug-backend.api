using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.api.Filters;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Mvc;

namespace cafedebug_backend.api.Controllers.Public;

/// <summary>
/// Public endpoints for browsing, searching, and playing podcast episodes.
/// </summary>
[ApiController]
[Produces("application/json")]
[Route("api/v1/public/episodes")]
[Tags("Public - Episodes")]
public class EpisodesController(IEpisodeService episodeService, TimeProvider clock) : ControllerBase
{
    /// <summary>
    /// Retrieves a paginated list of published podcast episodes.
    /// </summary>
    /// <param name="request">Pagination, filtering, and search parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A paginated list of public episodes.</returns>
    /// <response code="200">Returns the paginated episode list.</response>
    /// <response code="400">If query parameters fail validation.</response>
    [HttpGet]
    [GuestIdQuery]
    [ProducesResponseType(typeof(PublicEpisodeListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Result<PublicEpisodeListResponse>>> GetAllAsync(
        [FromQuery] PublicEpisodePageRequest request,
        CancellationToken cancellationToken)
    {
        var result = await episodeService.GetPublicEpisodesAsync(request, cancellationToken);
        var seconds = 180;
        if (result.IsSuccess && result.Value.NextReleaseUtc is { } next)
            seconds = (int)Math.Clamp((next - clock.GetUtcNow().UtcDateTime).TotalSeconds, 0, 180);
        var fresh = Math.Min(seconds, 120);
        Response.Headers.CacheControl = result.IsSuccess
            ? $"public, max-age={fresh}, stale-while-revalidate={seconds - fresh}"
            : "no-store";
        return result;
    }

    /// <summary>
    /// Resolves an episode by unique slug, with permanent 301 redirect for legacy numeric IDs.
    /// </summary>
    /// <param name="identifier">Unique episode slug or legacy numeric ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Episode details or a 301 redirect.</returns>
    /// <response code="200">Returns the episode details.</response>
    /// <response code="301">Redirects legacy numeric IDs to canonical slug URL.</response>
    /// <response code="404">If the episode is not found or not published.</response>
    [HttpGet("{identifier}")]
    [ProducesResponseType(typeof(PublicEpisodeDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status301MovedPermanently)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Result<PublicEpisodeDetailResponse>>> GetByIdentifierAsync(
        string identifier,
        CancellationToken cancellationToken)
    {
        if (int.TryParse(identifier, out var id))
        {
            Response.Headers.CacheControl = "no-store";
            var result = await episodeService.GetPublicEpisodeSlugByIdAsync(id, cancellationToken);
            if (result.IsFailure)
                return Result.Failure<PublicEpisodeDetailResponse>(result.Error);

            return RedirectPermanent($"/api/v1/public/episodes/{result.Value}");
        }

        var episode = await episodeService.GetPublicEpisodeBySlugAsync(identifier, cancellationToken);
        Response.Headers.CacheControl = episode.IsSuccess
            ? "public, max-age=300, stale-while-revalidate=120"
            : "no-store";

        return episode;
    }
}
