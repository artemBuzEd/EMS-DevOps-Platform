namespace BLL.DTOs.Responce;

// The wire shape of a paged list. PagedList<T> is a List<T>, so serializing it drops its totals.
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);
