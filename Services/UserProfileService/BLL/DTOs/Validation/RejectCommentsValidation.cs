using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class RejectCommentsValidation : AbstractValidator<RejectCommentsRequest>
{
    public RejectCommentsValidation()
    {
        RuleFor(request => request.Items).OneToOneHundredComments();
        RuleFor(request => request.ReasonCode)
            .Must(code => RejectReasonCodes.All.Contains(code))
            .WithMessage("Select a valid reason.");
        RuleFor(request => request.Note)
            .NotEmpty().When(request => request.ReasonCode == RejectReasonCodes.Other)
            .WithMessage("Explain the other reason.");
    }
}
