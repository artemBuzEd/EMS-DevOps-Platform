namespace DAL.Entities;

public enum ResultIgnoreReason
{
    StaleAttempt = 0,
    OldVersion = 1,
    NotPending = 2,
    CommentMissing = 3,
    Failed = 4
}
