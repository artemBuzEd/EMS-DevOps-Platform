using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public static class CommentItemsValidation
{
    public static IRuleBuilderOptions<T, CommentVersion[]> OneToOneHundredComments<T>(
        this IRuleBuilder<T, CommentVersion[]> rule) =>
        rule.Must(items => HasAllowedCount(items) && items.All(item => item is not null))
            .WithMessage(CountMessage);

    public static IRuleBuilderOptions<T, int[]> OneToOneHundredCommentIds<T>(this IRuleBuilder<T, int[]> rule) =>
        rule.Must(HasAllowedCount).WithMessage(CountMessage);

    private const string CountMessage = "Provide between 1 and 100 comments.";

    private static bool HasAllowedCount(Array? items) => items is { Length: >= 1 and <= 100 };
}
