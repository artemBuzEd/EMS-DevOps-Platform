using DAL.Entities;
using FluentValidation;

namespace BLL.DTOs.Validation;

internal static class CommentLengthValidation
{
    public static IRuleBuilderOptions<T, string> MaximumCommentLength<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(comment => comment is null || comment.EnumerateRunes().Count() <= UserComment.MaxTextLength)
            .WithMessage($"Comment must be {UserComment.MaxTextLength} characters or fewer.");
}
