using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public class ReleaseCommentsValidation : AbstractValidator<ReleaseCommentsRequest>
{
    public ReleaseCommentsValidation()
    {
        RuleFor(request => request.Items).OneToOneHundredComments();
    }
}
