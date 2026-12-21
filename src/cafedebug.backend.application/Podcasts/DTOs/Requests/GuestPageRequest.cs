namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

public sealed record GuestPageRequest
{
    public string? Search { get; init; }
    public string Status { get; init; } = "active";
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public string SortBy { get; init; } = "name";
    public bool Descending { get; init; }
}
