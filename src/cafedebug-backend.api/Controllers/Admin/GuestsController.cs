using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace cafedebug_backend.api.Controllers.Admin;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true)]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[Route("api/v1/admin/guests")]
[Tags("Admin - Guests")]
public sealed class GuestsController(IGuestService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<GuestProfileResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Result>> GetAll([FromQuery] GuestPageRequest request)
        => await service.GetAllAsync(request);

    [HttpPost]
    [ProducesResponseType(typeof(GuestDuplicateDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(GuestProfileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Result>> Create([FromBody] CreateGuestRequest request)
        => await service.CreateAsync(request);

    [HttpGet("{id:int:min(1)}")]
    [ProducesResponseType(typeof(GuestProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Result>> Get(int id) => await service.GetByIdAsync(id);

    [HttpDelete("{id:int:min(1)}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(GuestDeleteConflictDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<Result>> Delete(int id, [FromQuery] DeleteVersionRequest request)
        => await service.DeleteAsync(id, request.Version);

    [HttpPatch("{id:int:min(1)}/status")]
    [ProducesResponseType(typeof(GuestProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(VersionConflictDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<Result>> ChangeStatus(int id, [FromBody] GuestStatusRequest request)
        => await service.ChangeStatusAsync(id, request.Version, request.IsRetired!.Value);

    [HttpPatch("{id:int:min(1)}")]
    [ProducesResponseType(typeof(GuestProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(GuestUpdateConflictDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<Result>> Update(int id, [FromBody] UpdateGuestRequest request)
        => await service.UpdateAsync(id, request);
}
