using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Episodes;

public sealed class AdminEpisodePageValidator : AbstractValidator<AdminEpisodePageRequest>
{
    public AdminEpisodePageValidator() => RuleFor(r => r.GuestId).GreaterThan(0);
}
