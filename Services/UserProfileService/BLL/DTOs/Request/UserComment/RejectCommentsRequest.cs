namespace BLL.DTOs.Request.UserComment;

public sealed record RejectCommentsRequest(int[] Ids, string ReasonCode, string? Note);
