using System.ComponentModel.DataAnnotations;

namespace DAL.Entities.HelpModels;

public class AdminCommentParameters
{
    private const int MaxPageSize = 100;
    public const string NewestFirst = "newest";
    public const string OldestFirst = "oldest";

    public string? EventId { get; set; }
    public string? AuthorId { get; set; }
    public CommentStatus? Status { get; set; }

    [Range(0, 5)]
    public int? Rating { get; set; }

    // Both ends are inclusive.
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    public string? Search { get; set; }

    [AllowedValues(null, NewestFirst, OldestFirst)]
    public string? Sort { get; set; }

    // The upper bound keeps the number of skipped rows within int.
    [Range(1, int.MaxValue / MaxPageSize)]
    public int Page { get; set; } = 1;

    [Range(1, MaxPageSize)]
    public int PageSize { get; set; } = 20;
}
