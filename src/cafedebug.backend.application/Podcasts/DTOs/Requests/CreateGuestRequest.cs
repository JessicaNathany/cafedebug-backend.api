using System.Text.Json.Serialization;
using cafedebug_backend.domain.Podcasts;

namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateGuestRequest
{
    public string? Name { get; init; }
    public string? ProfilePhotoUrl { get; init; }
    public string? JobTitle { get; init; }
    public string? Company { get; init; }
    public string? LinkedInUrl { get; init; }
    public string? GitHubUrl { get; init; }
    public string? ShortDescription { get; init; }
    public int[]? ConfirmedDuplicateIds { get; init; }

    public GuestProfile ToProfile() => new(Name, ProfilePhotoUrl, JobTitle, Company, LinkedInUrl, GitHubUrl, ShortDescription);
}
