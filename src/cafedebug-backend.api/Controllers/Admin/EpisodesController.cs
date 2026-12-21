using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug_backend.api.Filters;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace cafedebug_backend.api.Controllers.Admin;

/// <summary>
/// Manages podcast episodes for administrators
/// </summary>
/// <remarks>
/// This controller provides CRUD operations for managing podcast episodes in the system.
/// All endpoints require administrative privileges.
/// </remarks>
[ApiController]
[Authorize]
[ResponseCache(NoStore = true)]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[Route("api/v1/admin/episodes")]
[Tags("Admin - Episodes")]
public class EpisodesController(IEpisodeService episodeService) : ControllerBase
{
    [HttpGet]
    [Route("{id:int}")]
    [ProducesResponseType(typeof(EpisodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Result>> Get(int id)
    {
        return await episodeService.GetByIdAsync(id);
    }
    
    [HttpPost]
    [ProducesResponseType(typeof(EpisodeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Result>> Create([FromBody] EpisodeRequest request)
    {
        return await episodeService.CreateAsync(request);
    }

    [HttpPut]
    [Route("{id:int}")]
    [ProducesResponseType(typeof(EpisodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(VersionConflictDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<Result>> Update(int id, [FromBody] UpdateEpisodeRequest request)
    {
        return await episodeService.UpdateAsync(id, request);
    }

    [HttpDelete]
    [Route("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(VersionConflictDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<Result>> Delete(int id, [FromQuery] DeleteVersionRequest request)
    {
        return await episodeService.DeleteAsync(id, request.Version);
    }

    [HttpGet]
    [GuestIdQuery]
    [ProducesResponseType(typeof(PagedResult<EpisodeResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<Result>> GetAll([FromQuery] AdminEpisodePageRequest request)
    {
        return await episodeService.GetAllAsync(request);
    }
}
