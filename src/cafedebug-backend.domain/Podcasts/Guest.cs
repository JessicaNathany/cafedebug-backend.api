using System.Globalization;
using System.Text;
using cafedebug_backend.domain.Errors;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.domain.Shared.Errors;

namespace cafedebug_backend.domain.Podcasts;

public sealed record GuestProfile(string? Name, string? ProfilePhotoUrl = null, string? JobTitle = null,
    string? Company = null, string? LinkedInUrl = null, string? GitHubUrl = null, string? ShortDescription = null)
{
    public const int TextLimit = 150;
    public const int JobTitleLimit = 100;
    public const int PhotoLimit = 2000;
    public const int SocialLimit = 500;
    public const int DescriptionLimit = 1000;

    public IEnumerable<Error> Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            yield return Error.ValidationError("name", "A guest name is required.");

        foreach (var (field, value, limit) in new[]
        {
            ("name", Name, TextLimit), ("jobTitle", JobTitle, JobTitleLimit), ("company", Company, TextLimit),
            ("profilePhotoUrl", ProfilePhotoUrl, PhotoLimit), ("linkedInUrl", LinkedInUrl, SocialLimit),
            ("gitHubUrl", GitHubUrl, SocialLimit), ("shortDescription", ShortDescription, DescriptionLimit)
        })
            if (value?.Trim().Length > limit)
                yield return Error.ValidationError(field, $"Use at most {limit} characters.");

        if (Clean(ProfilePhotoUrl) is { } photo && (!Uri.TryCreate(photo, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)))
            yield return Error.ValidationError("profilePhotoUrl", "Use an absolute HTTP or HTTPS image URL.");
        if (Clean(GitHubUrl) is { } github && !IsSocialProfile(github, github: true))
            yield return Error.ValidationError("gitHubUrl", "Use an HTTPS GitHub account URL.");
        if (Clean(LinkedInUrl) is { } linkedIn && !IsSocialProfile(linkedIn, github: false))
            yield return Error.ValidationError("linkedInUrl", "Use an HTTPS LinkedIn personal profile URL under /in/.");
    }

    private static bool IsSocialProfile(string value, bool github)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            return false;

        var path = uri.AbsolutePath[1..].TrimEnd('/').Split('/');
        if (github)
            return uri.Host is "github.com" or "www.github.com" && path is [var login] &&
                   login.Length > 0 && login.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
                   !login.StartsWith('-') && !login.EndsWith('-') && !login.Contains("--") &&
                   login.ToLowerInvariant() is not ("settings" or "login" or "explore" or "orgs" or "topics" or "search");

        var host = uri.Host;
        var linkedIn = host is "linkedin.com" or "www.linkedin.com" ||
            (host.Length == "br.linkedin.com".Length && host.EndsWith(".linkedin.com", StringComparison.Ordinal)
                && char.IsAsciiLetter(host[0]) && char.IsAsciiLetter(host[1]));
        return linkedIn && path is ["in", var handle] && handle.Length > 0 &&
               Uri.UnescapeDataString(handle).All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');
    }

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class Guest : Entity
{
    private Guest() { }

    public string Name { get; private set; } = string.Empty;
    public string? Company { get; private set; }
    public string? JobTitle { get; private set; }
    public string? ProfilePhotoUrl { get; private set; }
    public string? LinkedInUrl { get; private set; }
    public string? GitHubUrl { get; private set; }
    public string? ShortDescription { get; private set; }
    public bool IsRetired { get; private set; }
    public long Version { get; private set; } = 1;
    public DateTime? UpdatedAt { get; private set; }

    public void ChangeRetirement(bool retired, TimeProvider clock)
    {
        if (IsRetired == retired)
            return;
        IsRetired = retired;
        UpdatedAt = clock.GetUtcNow().UtcDateTime;
        Version++;
    }

    public GuestProfile Profile() => new(Name, ProfilePhotoUrl, JobTitle, Company, LinkedInUrl, GitHubUrl, ShortDescription);

    public void CorrectProfile(GuestProfile profile, TimeProvider clock)
    {
        var validated = Create(profile);
        if (validated.IsFailure)
            throw new ArgumentException(validated.Error.Message, nameof(profile));
        if (Profile() == validated.Value.Profile())
            return;
        Apply(profile);
        UpdatedAt = clock.GetUtcNow().UtcDateTime;
        Version++;
    }

    public static string NormalizeName(string value)
    {
        var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(string.Join(' ', words).Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();
    }

    private static bool SameAccount(string? left, string? right) =>
        left != null && right != null && string.Equals(new Uri(left).AbsolutePath.TrimEnd('/'),
            new Uri(right).AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public bool Matches(Guest other) =>
        NormalizeName(Name) == NormalizeName(other.Name) ||
        SameAccount(GitHubUrl, other.GitHubUrl) || SameAccount(LinkedInUrl, other.LinkedInUrl);

    public GuestDuplicateError? ReviewMatches(IEnumerable<Guest> profiles, int[]? confirmedIds, Guest? original = null)
    {
        var matches = profiles.Where(g => g.Id != original?.Id && Matches(g) && original?.Matches(g) != true)
            .OrderBy(g => g.Id).ToArray();
        return matches.Select(g => g.Id).SequenceEqual((confirmedIds ?? []).Order())
            ? null : new GuestDuplicateError(matches);
    }

    public static Result<Guest> Create(GuestProfile profile)
    {
        var error = profile.Validate().FirstOrDefault();
        if (error != null)
            return Result.Failure<Guest>(new Error(ErrorType.ValidationError, error.Message));

        var guest = new Guest();
        guest.Apply(profile);
        return guest;
    }

    private void Apply(GuestProfile profile)
    {
        Name = profile.Name!.Trim();
        Company = GuestProfile.Clean(profile.Company);
        JobTitle = GuestProfile.Clean(profile.JobTitle);
        ProfilePhotoUrl = GuestProfile.Clean(profile.ProfilePhotoUrl);
        LinkedInUrl = GuestProfile.Clean(profile.LinkedInUrl);
        GitHubUrl = GuestProfile.Clean(profile.GitHubUrl);
        ShortDescription = GuestProfile.Clean(profile.ShortDescription);
    }
}
