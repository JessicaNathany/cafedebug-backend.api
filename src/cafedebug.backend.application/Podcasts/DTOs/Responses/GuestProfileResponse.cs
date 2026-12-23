using cafedebug_backend.domain.Podcasts;

namespace cafedebug.backend.application.Podcasts.DTOs.Responses;

public sealed record GuestProfileResponse(int Id, string Name, string? ProfilePhotoUrl, string? JobTitle,
    string? Company, string? LinkedInUrl, string? GitHubUrl, string? ShortDescription, bool IsRetired, long Version);

public static class GuestMapping
{
    public static GuestProfileResponse ToProfileResponse(this Guest guest) => new(guest.Id, guest.Name,
        guest.ProfilePhotoUrl, guest.JobTitle, guest.Company, guest.LinkedInUrl, guest.GitHubUrl,
        guest.ShortDescription, guest.IsRetired, guest.Version);
}
