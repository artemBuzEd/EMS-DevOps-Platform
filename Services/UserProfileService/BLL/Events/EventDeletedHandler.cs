using BLL.Moderation;
using BLL.Services.Contracts;
using Common.Messaging;
using DAL.UoW;
using Microsoft.Extensions.Logging;

namespace BLL.Events;

// a repeated message finds nothing left to delete so no inbox is kept
public class EventDeletedHandler(
    IUnitOfWork unitOfWork,
    IUserCommentService userComments,
    ILogger<EventDeletedHandler> logger)
{
    public async Task<ResultDisposition> HandleAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (!EventDeleted.TryParse(body.Span, out var message, out var problem))
        {
            logger.LogWarning("Rejecting an unreadable event deleted message of {Length} bytes: {Problem}",
                body.Length, problem);
            return ResultDisposition.Reject;
        }

        try
        {
            var (authorIds, comments, calendarEntries) = await DeleteAsync(message.EventId, cancellationToken);
            foreach (var authorId in authorIds)
                await userComments.InvalidateAuthorCommentsAsync(authorId);

            logger.LogInformation(
                "Deleted {CommentCount} comments and {CalendarEntryCount} calendar entries of event {EventId}, correlation {CorrelationId}",
                comments, calendarEntries, message.EventId, message.CorrelationId);
            return ResultDisposition.Ack;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not clean up after event {EventId}, correlation {CorrelationId}",
                message.EventId, message.CorrelationId);
            return ResultDisposition.Requeue;
        }
    }

    private async Task<(IReadOnlyList<string> AuthorIds, int Comments, int CalendarEntries)> DeleteAsync(
        string eventId, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var authorIds = await unitOfWork.UserCommentRepository.GetAuthorIdsByEventIdAsync(eventId,
                cancellationToken);
            var comments = await unitOfWork.UserCommentRepository.DeleteByEventIdAsync(eventId, cancellationToken);
            var calendarEntries = await unitOfWork.UserEventCalendarRepository.DeleteByEventIdAsync(eventId,
                cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return (authorIds, comments, calendarEntries);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }
}
