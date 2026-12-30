namespace cafedebug.backend.application.Podcasts.DTOs.Responses;

public sealed record PublicEpisodeListResponse
{
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime? NextReleaseUtc { get; init; }

    public IReadOnlyList<PublicEpisodeItemResponse> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int PageCount { get; init; }
    public int TotalCount { get; init; }
}

public sealed record PublicEpisodeItemResponse
{
    public string Slug { get; init; } = string.Empty;
    public int Number { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public string PublishedAt { get; init; } = string.Empty;
    public int? DurationSeconds { get; init; }
    public string? AudioUrl { get; init; }
    public string? Url { get; init; }
    public string ImageUrl { get; init; } = string.Empty;
    public PublicCategoryResponse Category { get; init; } = null!;
    public IReadOnlyList<PublicGuestSummary> Guests { get; init; } = [];
}

public sealed record PublicCategoryResponse(string Key, string Name);
