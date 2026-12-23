using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using cafedebug_backend.domain.Podcasts;

namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateGuestRequest
{
    [Required]
    public long Version { get; init; }
    public int[]? ConfirmedDuplicateIds { get; init; }

    internal bool HasName { get; private init; }
    public string? Name { get; init { field = value; HasName = true; } }
    internal bool HasProfilePhotoUrl { get; private init; }
    public string? ProfilePhotoUrl { get; init { field = value; HasProfilePhotoUrl = true; } }
    internal bool HasJobTitle { get; private init; }
    public string? JobTitle { get; init { field = value; HasJobTitle = true; } }
    internal bool HasCompany { get; private init; }
    public string? Company { get; init { field = value; HasCompany = true; } }
    internal bool HasLinkedInUrl { get; private init; }
    public string? LinkedInUrl { get; init { field = value; HasLinkedInUrl = true; } }
    internal bool HasGitHubUrl { get; private init; }
    public string? GitHubUrl { get; init { field = value; HasGitHubUrl = true; } }
    internal bool HasShortDescription { get; private init; }
    public string? ShortDescription { get; init { field = value; HasShortDescription = true; } }

    public GuestProfile ToProfile(Guest? current = null) => new(
        HasName ? Name : current?.Name,
        HasProfilePhotoUrl ? ProfilePhotoUrl : current?.ProfilePhotoUrl,
        HasJobTitle ? JobTitle : current?.JobTitle,
        HasCompany ? Company : current?.Company,
        HasLinkedInUrl ? LinkedInUrl : current?.LinkedInUrl,
        HasGitHubUrl ? GitHubUrl : current?.GitHubUrl,
        HasShortDescription ? ShortDescription : current?.ShortDescription);
}
