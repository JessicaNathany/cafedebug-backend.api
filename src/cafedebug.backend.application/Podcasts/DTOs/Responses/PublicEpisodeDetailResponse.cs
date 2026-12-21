namespace cafedebug.backend.application.Podcasts.DTOs.Responses;

public sealed record PublicEpisodeDetailResponse
{
    public string Slug { get; init; } = string.Empty;
    public int Number { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string ImageUrl { get; init; } = string.Empty;
    public string AudioUrl { get; init; } = string.Empty;
    public int DurationSeconds { get; init; }
    public string PublishedAt { get; init; } = string.Empty;
    public IReadOnlyCollection<string>? Tags { get; init; }
    public PublicCategoryResponse Category { get; init; } = null!;
    public IReadOnlyList<PublicGuestDetail> Guests { get; init; } = [];
}
