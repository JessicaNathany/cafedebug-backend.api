using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Teams;
using cafedebug_backend.domain.Shared;
using Microsoft.AspNetCore.Mvc;

namespace cafedebug_backend.api.Controllers.Public;

[ApiController]
[Produces("application/json")]
[Route("api/v1/public/team-members")]
[Tags("Public - Team Members")]
public class TeamMembersController(ITeamMemberService teamMemberService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<TeamMemberResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<Result>> GetAllAsync([FromQuery] PageRequest request)
    {
        return await teamMemberService.GetAllAsync(request);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(TeamMemberResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Result>> GetByIdAsync(int id)
    {
        return await teamMemberService.GetByIdAsync(id);
    }
}
