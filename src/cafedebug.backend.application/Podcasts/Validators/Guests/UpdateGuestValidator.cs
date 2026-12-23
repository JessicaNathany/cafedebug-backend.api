using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Guests;

public sealed class UpdateGuestValidator : AbstractValidator<UpdateGuestRequest>
{
    public UpdateGuestValidator()
    {
        RuleFor(r => r.Version).GreaterThan(0).OverridePropertyName("version");
        RuleFor(r => r).Custom((request, context) =>
        {
            foreach (var error in request.ToProfile().Validate())
                if (error.Code != "name" || request.HasName)
                    context.AddFailure(error.Code, error.Message);
        });
    }
}
