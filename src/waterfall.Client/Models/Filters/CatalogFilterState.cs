// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Filters;

/// <summary>
/// Знімок локальних фільтрів і сортування каталогу для відновлення після перезапуску (REL-002).
/// Містить лише стабільні значення; estimated page/position не зберігаються.
/// </summary>
public sealed record CatalogFilterState : IFilterSnapshot
{
    public int Version { get; init; } = 1;
    public string SelectedSortOption { get; init; } = "За датою (спочатку нові)";
    public string SelectedSourceFilter { get; init; } = "Усі платформи";
    public string SelectedSalaryCurrency { get; init; } = "$ USD";
    public string SelectedFormat { get; init; } = "Усі формати";
    public string SelectedCategory { get; init; } = "Усі категорії";
    public string UnifiedCompanyFilter { get; init; } = string.Empty;
    public string SkillFilter { get; init; } = string.Empty;
    public string MinSalaryFilter { get; init; } = string.Empty;
    public string MaxSalaryFilter { get; init; } = string.Empty;
    public bool UnifiedTitleOnly { get; init; }
    public bool UnifiedOnlyWithSalary { get; init; }
    public bool UnifiedOnlyActive { get; init; }
    public bool UnifiedHideViewed { get; init; }
    public bool UnifiedIncludeNoSalary { get; init; }
    public bool WhiteListMatchAll { get; init; }
    public bool UnifiedIsRemote { get; init; }
    public List<string> WhiteListWords { get; init; } = [];
    public List<string> BanListWords { get; init; } = [];
}
