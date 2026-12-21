using cafedebug.backend.application.Common.Mappings;
using cafedebug.backend.application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Guests;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Shared;

namespace cafedebug.backend.application.Podcasts.Services;

public sealed class GuestService(IGuestRepository guests, ICacheService cache, ILogger<GuestService> logger) : IGuestService
{
    public async Task<Result> DeleteAsync(int id, long version)
    {
        var deleted = await guests.DeleteAsync(id, version);
        return deleted.IsFailure ? Result.Failure(deleted.Error) : Result.Success();
    }

    public async Task<Result<GuestProfileResponse>> ChangeStatusAsync(int id, long version, bool retired)
        => await AfterChangeAsync(await guests.ChangeStatusAsync(id, version, retired), version);

    public async Task<Result<GuestProfileResponse>> UpdateAsync(int id, UpdateGuestRequest request)
    {
        var current = await guests.GetByIdAsync(id);
        if (current == null)
            return Result.Failure<GuestProfileResponse>(GuestError.NotFound(id));
        if (current.Version != request.Version)
            return Result.Failure<GuestProfileResponse>(GuestError.VersionConflict(current.Version));

        var proposed = Guest.Create(request.ToProfile(current));
        if (proposed.IsFailure)
            return Result.Failure<GuestProfileResponse>(proposed.Error);
        var saved = await guests.UpdateAsync(current, proposed.Value, request.ConfirmedDuplicateIds);
        return await AfterChangeAsync(saved, request.Version);
    }

    private async Task<Result<GuestProfileResponse>> AfterChangeAsync(Result<Guest> saved, long previousVersion)
    {
        if (saved.IsFailure)
            return Result.Failure<GuestProfileResponse>(saved.Error);
        if (saved.Value.Version != previousVersion)
            await EpisodeCache.InvalidateAfterCommitAsync(cache, logger);
        return saved.Value.ToProfileResponse();
    }

    public async Task<Result<PagedResult<GuestProfileResponse>>> GetAllAsync(GuestPageRequest request)
    {
        bool? retired = request.Status switch { "all" => null, "retired" => true, _ => false };
        var page = await guests.FindAsync(request.Search, retired, request.Page, request.PageSize, request.Descending);
        return page.MapToPagedResult(g => g.ToProfileResponse());
    }

    public async Task<Result<GuestProfileResponse>> CreateAsync(CreateGuestRequest request)
    {
        var result = Guest.Create(request.ToProfile());
        if (result.IsFailure)
            return Result.Failure<GuestProfileResponse>(result.Error);

        var saved = await guests.CreateAsync(result.Value, request.ConfirmedDuplicateIds);
        return saved.IsFailure ? Result.Failure<GuestProfileResponse>(saved.Error) : saved.Value.ToProfileResponse();
    }

    public async Task<Result<GuestProfileResponse>> GetByIdAsync(int id)
    {
        var guest = await guests.GetByIdAsync(id);
        return guest == null
            ? Result.Failure<GuestProfileResponse>(GuestError.NotFound(id))
            : guest.ToProfileResponse();
    }
}
