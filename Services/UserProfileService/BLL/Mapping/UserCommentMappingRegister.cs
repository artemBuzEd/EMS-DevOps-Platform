using BLL.DTOs.Responce;
using DAL.Entities;
using Mapster;

namespace BLL.Mapping;

public class UserCommentMappingRegister : IRegister
{
    // authors must not learn whether a comment is pending or in review
    public void Register(TypeAdapterConfig config) =>
        config.NewConfig<UserComment, UserCommentResponceDTO>()
            .Map(response => response.status, comment =>
                comment.status == CommentStatus.Published ? "Published"
                : comment.status == CommentStatus.Rejected ? "Rejected"
                : "AwaitingReview")
            .Ignore(response => response.awaiting_since);
}
