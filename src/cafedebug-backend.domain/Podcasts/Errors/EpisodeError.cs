using cafedebug_backend.domain.Errors;
using cafedebug_backend.domain.Shared.Errors;

namespace cafedebug_backend.domain.Podcasts.Errors;

public static class EpisodeError
{
    public static VersionConflictError VersionConflict(long currentVersion) =>
        new("Episode.VersionConflict", "The episode has changed. Reload it before trying again.", currentVersion);

    public static Error AlreadyExists(string message)
    {
       return  new Error(ErrorType.ExistingRegister, $"Already exists an episode with the title {message}");
    }

    public static Error NotFound(int episodeId)
    {
        return new Error(ErrorType.ResourceNotFound, $"Episode with id {episodeId} not found");
    }

    public static Error InvalidSlug(string message)
    {
        return new Error(ErrorType.ValidationError, message);
    }

    public static Error DuplicateSlug(string slug)
    {
        return InvalidSlug($"An episode already uses the slug '{slug}'. Choose a different slug.");
    }

    public static Error InvalidAudioUrl()
    {
        return new Error(ErrorType.ValidationError, "A direct HTTP or HTTPS audio URL of at most 2000 characters is required.");
    }

    public static Error InvalidDuration(string message)
    {
        return new Error(ErrorType.ValidationError, message);
    }

    public static Error NotFoundBySlug(string slug)
    {
        return new Error(ErrorType.ResourceNotFound, $"Episode with slug '{slug}' not found");
    }
}
