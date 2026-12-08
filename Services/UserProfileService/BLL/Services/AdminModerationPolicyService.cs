using BLL.DTOs.Request.ModerationPolicy;
using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.UoW;
using Microsoft.Extensions.Logging;

namespace BLL.Services;

public class AdminModerationPolicyService(IUnitOfWork unitOfWork, ILogger<AdminModerationPolicyService> logger)
    : IAdminModerationPolicyService
{
    public async Task<ModerationPolicyResponse> GetAsync(CancellationToken cancellationToken) =>
        ToResponse(await unitOfWork.ModerationRepository.GetPolicyAsync(cancellationToken));

    public async Task<ModerationPolicyUpdateResult> UpdateAsync(UpdateModerationPolicyRequest request,
        string actorId, CancellationToken cancellationToken)
    {
        var expectedVersion = request.Version!.Value;
        var reason = request.Reason!.Trim();
        var policy = new ModerationPolicy
        {
            mode = Enum.Parse<ModerationMode>(request.Mode!),
            review_threshold = request.ReviewThreshold!.Value,
            reject_threshold = request.RejectThreshold!.Value,
            hate_review_threshold = request.HateReviewThreshold!.Value,
            auto_reject_enabled = request.AutoRejectEnabled!.Value,
            version = expectedVersion + 1,
            updated_at = UtcNowToTheMicrosecond(),
            updated_by = actorId
        };

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            if (!await unitOfWork.ModerationRepository.ReplacePolicyAsync(policy, expectedVersion, cancellationToken))
            {
                await unitOfWork.RollbackTransactionAsync(cancellationToken);
                return new ModerationPolicyUpdateResult(false, await GetAsync(cancellationToken));
            }

            unitOfWork.ModerationRepository.AddPolicyChange(ModerationPolicyHistory.Of(policy, reason));
            await unitOfWork.CompleteAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        logger.LogInformation(
            "Admin {AdminId} changed the moderation policy to version {PolicyVersion}: mode {Mode}, review threshold {ReviewThreshold}, reject threshold {RejectThreshold}, hate review threshold {HateReviewThreshold}, auto reject {AutoRejectEnabled}, reason {Reason}",
            actorId, policy.version, policy.mode, policy.review_threshold, policy.reject_threshold,
            policy.hate_review_threshold, policy.auto_reject_enabled, reason);

        return new ModerationPolicyUpdateResult(true, ToResponse(policy));
    }

    public async Task<PagedResponse<ModerationPolicyChangeResponse>> GetHistoryAsync(
        ModerationPolicyHistoryParameters parameters, CancellationToken cancellationToken)
    {
        var changes = await unitOfWork.ModerationRepository.GetPolicyHistoryAsync(parameters, cancellationToken);
        var items = changes
            .Select(c => new ModerationPolicyChangeResponse(c.version, c.mode.ToString(), c.review_threshold,
                c.reject_threshold, c.hate_review_threshold, c.auto_reject_enabled, AsUtc(c.changed_at),
                c.changed_by, c.reason))
            .ToList();

        return new PagedResponse<ModerationPolicyChangeResponse>(
            items, changes.TotalCount, changes.CurrentPage, changes.PageSize);
    }

    private static ModerationPolicyResponse ToResponse(ModerationPolicy policy) => new(
        policy.mode.ToString(), policy.review_threshold, policy.reject_threshold, policy.hate_review_threshold,
        policy.auto_reject_enabled, policy.version, AsUtc(policy.updated_at), policy.updated_by);

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    // postgres keeps microseconds so the saved response matches later reads
    private static DateTime UtcNowToTheMicrosecond()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}
