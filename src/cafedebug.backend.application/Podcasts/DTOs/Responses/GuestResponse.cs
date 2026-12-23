namespace cafedebug.backend.application.Podcasts.DTOs.Responses;

public sealed record PublicGuestSummary(int Id, string Name, string? ProfilePhotoUrl);
public sealed record PublicGuestDetail(int Id, string Name, string? ProfilePhotoUrl, string? JobTitle,
    string? Company, string? LinkedInUrl, string? GitHubUrl, string? ShortDescription);
