using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug_backend.domain.Shared;

namespace cafedebug.backend.application.Podcasts.Interfaces.Guests;

public interface IGuestService
{
    Task<Result> DeleteAsync(int id, long version);
    Task<Result<GuestProfileResponse>> CreateAsync(CreateGuestRequest request);
    Task<Result<GuestProfileResponse>> UpdateAsync(int id, UpdateGuestRequest request);
    Task<Result<GuestProfileResponse>> ChangeStatusAsync(int id, long version, bool retired);
    Task<Result<GuestProfileResponse>> GetByIdAsync(int id);
    Task<Result<PagedResult<GuestProfileResponse>>> GetAllAsync(GuestPageRequest request);
}
