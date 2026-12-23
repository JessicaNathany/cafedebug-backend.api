using cafedebug_backend.domain.Errors;
using cafedebug_backend.domain.Shared.Errors;

namespace cafedebug_backend.domain.Podcasts.Errors;

public sealed class GuestDuplicateError(IReadOnlyList<Guest> candidates)
    : Error("Guest.DuplicateConfirmationRequired", "Review the current possible matches before saving.")
{
    public IReadOnlyList<Guest> Candidates { get; } = candidates;
}

public sealed class GuestHasAppearancesError(int count)
    : Error("Guest.HasAppearances", "Remove the guest's remaining credits before deleting this profile.")
{
    public int AppearanceCount { get; } = count;
}

public static class GuestError
{
    public static VersionConflictError VersionConflict(long currentVersion) =>
        new("Guest.VersionConflict", "The guest has changed. Reload the profile before trying again.", currentVersion);

    public static Error NotFound(int id) => new(ErrorType.ResourceNotFound, $"Guest with id {id} not found.");
}
