using FluentValidation;

namespace Application.Events.Queries.GetAdminEventsQuery;

public class GetAdminEventsQueryValidator : AbstractValidator<GetAdminEventsQuery>
{
    public const int MaxPageSize = 100;
    // keeps (page - 1) * pageSize inside int
    public const int MaxPage = int.MaxValue / MaxPageSize;

    public GetAdminEventsQueryValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, MaxPage)
            .WithMessage($"Page must be between 1 and {MaxPage}.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, MaxPageSize)
            .WithMessage($"Page size must be between 1 and {MaxPageSize}.");
    }
}
