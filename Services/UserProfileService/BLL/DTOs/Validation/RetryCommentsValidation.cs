using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class RetryCommentsValidation : AbstractValidator<RetryCommentsRequest>
{
    public RetryCommentsValidation()
    {
        RuleFor(request => request.Ids)
            .Must(ids => ids is { Length: >= 1 and <= 100 })
            .WithMessage("Provide between 1 and 100 comments.");
    }
}
