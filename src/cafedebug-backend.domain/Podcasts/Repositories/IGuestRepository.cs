using cafedebug_backend.domain.Shared;

namespace cafedebug_backend.domain.Podcasts.Repositories;

public interface IGuestRepository
{
    Task<Result<Guest>> DeleteAsync(int id, long version);
    Task<Result<Guest>> CreateAsync(Guest guest, int[]? confirmedDuplicateIds);
    Task<Result<Guest>> UpdateAsync(Guest original, Guest proposed, int[]? confirmedDuplicateIds);
    Task<Guest?> GetByIdAsync(int id);
    Task<Result<Guest>> ChangeStatusAsync(int id, long version, bool retired);
    Task<IPagedResult<Guest>> FindAsync(string? search, bool? retired, int page, int pageSize, bool descending);
}
