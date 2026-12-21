using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Guests;

public sealed class GuestPageValidator : AbstractValidator<GuestPageRequest>
{
    public GuestPageValidator()
    {
        RuleFor(p => p.Page).GreaterThan(0);
        RuleFor(p => p.PageSize).InclusiveBetween(1, 100);
        RuleFor(p => p.Status).Must(s => s is "active" or "retired" or "all").WithMessage("Use active, retired or all.");
        RuleFor(p => p.SortBy).Equal("name");
    }
}
