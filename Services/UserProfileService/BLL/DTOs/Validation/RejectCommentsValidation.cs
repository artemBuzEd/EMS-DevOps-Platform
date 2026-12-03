using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class RejectCommentsValidation : AbstractValidator<RejectCommentsRequest>
{
    public RejectCommentsValidation()
    {
        RuleFor(request => request.Ids)
            .Must(ids => ids is { Length: >= 1 and <= 100 })
            .WithMessage("Provide between 1 and 100 comment IDs.");
        RuleFor(request => request.ReasonCode)
            .Must(code => code is "spam" or "toxic" or "harassment" or "off-topic" or "other")
            .WithMessage("Select a valid reason.");
        RuleFor(request => request.Note)
            .NotEmpty().When(request => request.ReasonCode == "other")
            .WithMessage("Explain the other reason.");
    }
}
