using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation.CreateValidation;

public class UserCommentCreateValidation : AbstractValidator<UserCommentCreateRequestDTO>
{
    public UserCommentCreateValidation()
    {
        RuleFor(u => u.event_id).Must(EventIdValidation.IsValid).WithMessage("event id must be a 24-character hexadecimal ObjectId");
        RuleFor(u => u.comment)
            .NotNull().NotEmpty().WithMessage("comment cannot be empty or null")
            .MaximumCommentLength();
        RuleFor(u => u.rating).GreaterThanOrEqualTo(0).LessThanOrEqualTo(5).WithMessage("rating cannot be less than 0 and greater than 5 ");
    }
}
