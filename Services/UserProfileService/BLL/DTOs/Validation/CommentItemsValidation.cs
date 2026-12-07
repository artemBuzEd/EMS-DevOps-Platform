using BLL.DTOs.Request.UserComment;
using FluentValidation;

namespace BLL.DTOs.Validation;

public static class CommentItemsValidation
{
    public static IRuleBuilderOptions<T, CommentVersion[]> OneToOneHundredComments<T>(
        this IRuleBuilder<T, CommentVersion[]> rule) =>
        rule.Must(items => items is { Length: >= 1 and <= 100 } && items.All(item => item is not null))
            .WithMessage("Provide between 1 and 100 comments.");
}
