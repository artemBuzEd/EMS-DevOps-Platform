using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class RetryCommentsValidation : AbstractValidator<RetryCommentsRequest>
{
    public RetryCommentsValidation()
    {
        RuleFor(request => request.Ids).OneToOneHundredCommentIds();
    }
}
