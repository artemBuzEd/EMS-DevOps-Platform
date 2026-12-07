using System.Text.Json.Serialization;

namespace BLL.DTOs.Request.UserComment;

public sealed record RestoreCommentRequest([property: JsonRequired] int Version);
