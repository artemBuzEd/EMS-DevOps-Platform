using System.Text.Json.Serialization;

namespace BLL.DTOs.Request.UserComment;

public sealed record CommentVersion(
    [property: JsonRequired] int Id,
    [property: JsonRequired] int Version);
