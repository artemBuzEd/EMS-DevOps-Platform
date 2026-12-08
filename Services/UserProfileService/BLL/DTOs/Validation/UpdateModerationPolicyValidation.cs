using BLL.DTOs.Request.ModerationPolicy;
using DAL.Entities;
using FluentValidation;

namespace BLL.DTOs.Validation;

// mirrors the check constraints on moderation_policy
public class UpdateModerationPolicyValidation : AbstractValidator<UpdateModerationPolicyRequest>
{
    public UpdateModerationPolicyValidation()
    {
        RuleFor(request => request.Mode)
            .Must(mode => Enum.GetNames<ModerationMode>().Contains(mode))
            .WithMessage("Select Normal, Bypass or Hold.");

        RuleFor(request => request.ReviewThreshold).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Enter a review threshold.")
            .InclusiveBetween(0m, 1m).WithMessage("The review threshold must be between 0 and 1.")
            .Must((request, review) => review < request.RejectThreshold)
            .When(request => request.RejectThreshold is not null, ApplyConditionTo.CurrentValidator)
            .WithMessage("The review threshold must be below the reject threshold.");

        RuleFor(request => request.RejectThreshold).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Enter a reject threshold.")
            .InclusiveBetween(0m, 1m).WithMessage("The reject threshold must be between 0 and 1.");

        RuleFor(request => request.HateReviewThreshold).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Enter a hate review threshold.")
            .InclusiveBetween(0m, 1m).WithMessage("The hate review threshold must be between 0 and 1.")
            .Must((request, hateReview) => hateReview < request.ReviewThreshold)
            .When(request => request.ReviewThreshold is not null, ApplyConditionTo.CurrentValidator)
            .WithMessage("The hate review threshold must be below the review threshold.");

        RuleFor(request => request.AutoRejectEnabled).NotNull().WithMessage("Choose whether auto-reject is on.");
        RuleFor(request => request.Version).NotNull().WithMessage("Send the version you are changing.");
        RuleFor(request => request.Reason).NotEmpty().WithMessage("Enter a reason.");
    }
}
