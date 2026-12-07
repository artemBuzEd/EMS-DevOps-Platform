namespace DAL.Entities;

public enum CommentStatus
{
    Published = 0,
    Rejected = 1,
    Pending = 2,
    InReview = 3
}

public static class CommentStatusExtensions
{
    public static bool IsAwaitingReview(this CommentStatus status) =>
        status is CommentStatus.Pending or CommentStatus.InReview;
}
