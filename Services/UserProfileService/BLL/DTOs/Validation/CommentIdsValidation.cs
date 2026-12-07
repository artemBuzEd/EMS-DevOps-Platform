using FluentValidation;

namespace BLL.DTOs.Validation;

public static class CommentIdsValidation
{
    public static IRuleBuilderOptions<T, int[]> OneToOneHundredIds<T>(this IRuleBuilder<T, int[]> rule) =>
        rule.Must(ids => ids is { Length: >= 1 and <= 100 })
            .WithMessage("Provide between 1 and 100 comment IDs.");
}
