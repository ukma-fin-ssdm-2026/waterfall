// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Filters;

/// <summary>
/// Знімок фільтрів вкладки «База вакансій» для відновлення після перезапуску (REL-002).
/// </summary>
public sealed record DatabaseFilterState : IFilterSnapshot
{
    public int Version { get; init; } = 1;
    public string SearchText { get; init; } = string.Empty;
    public bool IncludeDou { get; init; } = true;
    public bool IncludeWorkUa { get; init; } = true;
    public bool IncludeDjinni { get; init; } = true;
    public bool IncludeRobotaUa { get; init; } = true;
    public string SelectedCategoryGroup { get; init; } = "Усі групи";
    public string SelectedCategory { get; init; } = "Усі категорії";
    public string SelectedWorkFormat { get; init; } = "Усі формати";
    public string SelectedExperience { get; init; } = "Будь-який досвід";
    public string SelectedLocation { get; init; } = "Усі міста";
    public string LocationFilter { get; init; } = string.Empty;
    public string CompanyFilter { get; init; } = string.Empty;
    public string SkillsFilter { get; init; } = string.Empty;
    public string MinSalaryFilter { get; init; } = string.Empty;
    public string MaxSalaryFilter { get; init; } = string.Empty;
    public string SelectedSalaryCurrency { get; init; } = "$ USD";
    public string SelectedFreshness { get; init; } = "За весь час";
    public string SelectedStatus { get; init; } = "Усі статуси";
    public string SelectedSortOption { get; init; } = "За датою публікації (спочатку нові)";
    public bool OnlyWithSalary { get; init; }
    public bool IncludeNoSalary { get; init; }
    public bool OnlySaved { get; init; }
    public bool HideViewed { get; init; }
    public bool TitleOnly { get; init; }
    public bool WhiteListMatchAll { get; init; }
    public List<string> WhiteListWords { get; init; } = [];
    public List<string> BanListWords { get; init; } = [];
}
