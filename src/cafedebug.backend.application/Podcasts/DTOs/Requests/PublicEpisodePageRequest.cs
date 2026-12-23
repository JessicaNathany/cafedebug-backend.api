namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

public sealed record PublicEpisodePageRequest
{
    public string? Search { get; init; }
    public string? Category { get; init; }
    public int? GuestId { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 6;
    public string? SortBy { get; init; } = "publishedAt";
    public bool Descending { get; init; } = true;
}
