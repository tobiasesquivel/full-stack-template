using FluentValidation;

namespace TemplateApp.Features.Auth.OpenSession;

internal sealed class OpenSessionCommandValidator : AbstractValidator<OpenSessionCommand>
{
    public OpenSessionCommandValidator()
    {
        RuleFor(x => x.UserName)
            .NotNull()
            .WithMessage("UserName must not be null.");

        RuleFor(x => x.Password)
            .NotNull()
            .WithMessage("Password must not be null.");
    }
}
