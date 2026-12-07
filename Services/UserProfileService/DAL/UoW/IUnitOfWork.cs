using DAL.Repositories;
using DAL.Repositories.Contracts;

namespace DAL.UoW;

public interface IUnitOfWork
{
    IUserProfileRepository UserProfileRepository { get; }
    IUserCommentRepository UserCommentRepository { get; }
    IUserEventCalendarRepository UserEventCalendarRepository { get; }
    ITrainingSampleRepository TrainingSampleRepository { get; }
    IModerationRepository ModerationRepository { get; }
    
    Task BeginTransactionAsync(CancellationToken cancellationToken);
    Task CommitTransactionAsync(CancellationToken cancellationToken);
    Task RollbackTransactionAsync(CancellationToken cancellationToken);
    Task<int> CompleteAsync(CancellationToken cancellationToken);
    void DiscardChanges();
}
