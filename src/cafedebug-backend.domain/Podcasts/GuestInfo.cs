using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;

namespace cafedebug_backend.domain.Podcasts;

public sealed record GuestInfo
{
    public const int MaxNameLength = 150;

    public string Name { get; private set; } = string.Empty;
    public string? AvatarUrl { get; private set; }

    private GuestInfo() { }

    private GuestInfo(string name, string? avatarUrl)
    {
        Name = name;
        AvatarUrl = avatarUrl;
    }

    public static Result<GuestInfo?> Create(string? name, string? avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Success<GuestInfo?>(null);

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
            return Result.Failure<GuestInfo?>(EpisodeError.InvalidGuestName($"Guest name cannot exceed {MaxNameLength} characters."));

        var normalizedAvatar = string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim();

        return Result.Success<GuestInfo?>(new GuestInfo(trimmedName, normalizedAvatar));
    }
}
