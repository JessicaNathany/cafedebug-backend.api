using System.Text.RegularExpressions;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;

namespace cafedebug_backend.domain.Podcasts;

public sealed partial record EpisodeSlug
{
    public const int MaxLength = 150;

    public string Value { get; }

    private EpisodeSlug(string value)
    {
        Value = value;
    }

    public static Result<EpisodeSlug> Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result.Failure<EpisodeSlug>(EpisodeError.InvalidSlug("Slug cannot be null or empty."));

        var trimmed = value.Trim();

        if (trimmed.Length > MaxLength)
            return Result.Failure<EpisodeSlug>(EpisodeError.InvalidSlug($"Slug cannot exceed {MaxLength} characters."));

        if (trimmed.All(char.IsAsciiDigit))
            return Result.Failure<EpisodeSlug>(EpisodeError.InvalidSlug("Slug cannot be purely numeric."));

        if (!SlugRegex().IsMatch(trimmed))
            return Result.Failure<EpisodeSlug>(EpisodeError.InvalidSlug("Slug must follow kebab-case format."));

        return Result.Success(new EpisodeSlug(trimmed));
    }

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugRegex();

    public static EpisodeSlug FromTitle(string title, int episodeNumber)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(episodeNumber);

        var suffix = FormattableString.Invariant($"-{episodeNumber}");
        var prefix = CatalogSlug.Normalize(title, MaxLength - suffix.Length);
        return new EpisodeSlug((prefix.Length == 0 ? "episode" : prefix) + suffix);
    }

    public override string ToString() => Value;

    public static implicit operator string(EpisodeSlug slug) => slug.Value;
}
