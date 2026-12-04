using System.ComponentModel.DataAnnotations;

namespace DAL.Entities.HelpModels;

public class AdminUserParameters
{
    private const int MaxPageSize = 100;

    public string? Search { get; set; }

    public bool? Suspended { get; set; }

    [Range(1, int.MaxValue / MaxPageSize)]
    public int Page { get; set; } = 1;

    [Range(1, MaxPageSize)]
    public int PageSize { get; set; } = 20;
}
