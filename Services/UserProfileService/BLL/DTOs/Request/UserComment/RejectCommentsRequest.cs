namespace BLL.DTOs.Request.UserComment;

public sealed record RejectCommentsRequest(CommentVersion[] Items, string ReasonCode, string? Note);
