using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Episodes;

public class PublicEpisodePageRequestValidator : AbstractValidator<PublicEpisodePageRequest>
{
    private static readonly string[] AllowedSortBy = ["publishedat", "number", "title"];

    public PublicEpisodePageRequestValidator()
    {
        RuleFor(x => x.GuestId).GreaterThan(0);

        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("Page number must be at least 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 50)
            .WithMessage("Page size must be between 1 and 50 items.");

        RuleFor(x => x.SortBy)
            .Must(sortBy => string.IsNullOrWhiteSpace(sortBy) || AllowedSortBy.Contains(sortBy.Trim().ToLowerInvariant()))
            .WithMessage("SortBy must be one of: 'publishedAt', 'number', 'title'.");

        RuleFor(x => x.Search)
            .MaximumLength(100);

        RuleFor(x => x.Category)
            .MaximumLength(50)
            .Matches(@"\A[a-z0-9-]+\z")
            .WithMessage("Category must contain only lowercase letters, numbers, and hyphens.");
    }
}
