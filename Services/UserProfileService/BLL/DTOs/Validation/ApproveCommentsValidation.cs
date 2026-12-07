using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class ApproveCommentsValidation : AbstractValidator<ApproveCommentsRequest>
{
    public ApproveCommentsValidation()
    {
        RuleFor(request => request.Items).OneToOneHundredComments();
    }
}
