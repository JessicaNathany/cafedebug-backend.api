using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Guests;

public sealed class GuestStatusValidator : AbstractValidator<GuestStatusRequest>
{
    public GuestStatusValidator()
    {
        RuleFor(s => s.Version).GreaterThan(0).OverridePropertyName("version");
        RuleFor(s => s.IsRetired).NotNull().OverridePropertyName("isRetired");
    }
}
