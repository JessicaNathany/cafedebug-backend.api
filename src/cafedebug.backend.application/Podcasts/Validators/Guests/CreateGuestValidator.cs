using cafedebug.backend.application.Podcasts.DTOs.Requests;
using FluentValidation;

namespace cafedebug.backend.application.Podcasts.Validators.Guests;

public sealed class CreateGuestValidator : AbstractValidator<CreateGuestRequest>
{
    public CreateGuestValidator()
    {
        RuleFor(r => r).Custom((request, context) =>
        {
            foreach (var error in request.ToProfile().Validate())
                context.AddFailure(error.Code, error.Message);
        });
    }
}
