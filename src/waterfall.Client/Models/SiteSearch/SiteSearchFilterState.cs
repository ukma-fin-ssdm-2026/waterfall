// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Models.Filters;

namespace Waterfall.Client.Models.SiteSearch;

/// <summary>
/// Знімок форм пошуку на сайтах для відновлення після перезапуску (REL-002).
/// Локальні фільтри каталогу зберігає окремо CatalogViewModel (<see cref="CatalogFilterState"/>),
/// вибір самих сайтів — ParseSitePreferences в UI.
/// </summary>
public sealed record SiteSearchFilterState : IFilterSnapshot
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Значення полів форм за назвою властивості ViewModel (див. CatalogSiteFilterFields).</summary>
    public Dictionary<string, string>? Fields { get; init; }

    /// <summary>Позначені галочки Work.ua (сфери, зайнятість, мови) у вигляді «параметр=код».</summary>
    public List<string>? Choices { get; init; }
}
