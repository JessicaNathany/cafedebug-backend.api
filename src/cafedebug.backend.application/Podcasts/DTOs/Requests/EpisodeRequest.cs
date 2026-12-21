using cafedebug_backend.domain.Podcasts;

namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

public record EpisodeRequest
{
    public string Title { get; init; }
    public string Description { get; init; }
    public string ShortDescription { get; init; }
    public string Url { get; init; }
    public string ImageUrl { get; init; }
    public List<string>? Tags { get; init; }
    public DateTime PublishedAt { get; init; }
    public string Status { get; init; }
    public int Number { get; init; }
    public int CategoryId { get; init; }
    public string? Slug { get; init; }
    public string? AudioUrl { get; init; }
    public int? DurationSeconds { get; init; }
    public int[]? GuestIds { get; init; }
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtraFields { get; init; }
    
    public Episode ToEpisode(TimeProvider timeProvider)
    {
        return new Episode(
            Title,
            Description,
            ShortDescription,
            Url,
            ImageUrl,
            Tags,
            PublishedAt,
            Status,
            Number,
            CategoryId,
            timeProvider);
    }
}

public sealed record UpdateEpisodeRequest : EpisodeRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    public long Version { get; init; }
}

public sealed record DeleteVersionRequest
{
    [System.ComponentModel.DataAnnotations.Required]
    public long Version { get; init; }
}
