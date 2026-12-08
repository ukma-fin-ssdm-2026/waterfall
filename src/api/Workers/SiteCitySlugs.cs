// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: коди міст в адресах Work.ua і Robota.ua для живого пошуку ШІ-консультанта (issue #62); перевірено: тести SiteCitySlugsTests, адреси Robota.ua звірено в браузері 08.12.2026 (zhitomir), коди Work.ua — з таблиці каталогу клієнта, самоперевірка автора (§8)

using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Api.Workers;

/// <summary>
/// Work.ua і Robota.ua пишуть ті самі міста в адресі по-різному (Житомир: zhytomyr і zhitomir), а модель
/// ШІ-консультанта називає місто латиницею як прийдеться (vinnytsia, vinnytsya, vinnitsa). Неправильний код
/// дає на Robota.ua сторінку «такої сторінки не існує», на Work.ua — чужий список, тож пошук мовчки нічого не знаходив.
/// Таблиця збігається з міськими списками каталогу клієнта (CatalogViewModel).
/// </summary>
public static class SiteCitySlugs
{
    private sealed record City(string WorkUa, string RobotaUa, params string[] Aliases);

    private static readonly City[] Cities =
    [
        new("kyiv", "kyiv", "kiev"),
        new("lviv", "lviv", "lvov"),
        new("dnipro", "dnipro", "dnepr", "dnipropetrovsk"),
        new("odesa", "odessa"),
        new("kharkiv", "kharkiv", "kharkov"),
        new("vinnytsya", "vinnytsia", "vinnitsa", "vinnytsa"),
        new("zaporizhzhya", "zaporizhia", "zaporizhzhia", "zaporozhye"),
        new("ivano-frankivsk", "ivano-frankivsk", "ivano-frankovsk"),
        new("ternopil", "ternopil", "ternopol"),
        new("poltava", "poltava"),
        new("rivne", "rivne", "rovno"),
        new("khmelnytskyi", "khmelnytskyi", "khmelnytskyy", "khmelnitsky", "khmelnytsky"),
        new("cherkasy", "cherkasy", "cherkassy"),
        new("chernivtsi_cv", "chernivtsi", "chernovtsy"),
        new("zhytomyr", "zhitomir"),
        new("uzhhorod", "uzhhorod", "uzhgorod"),
        new("lutsk", "lutsk"),
        new("mykolaiv_nk", "mykolaiv", "nikolaev", "mykolayiv"),
        new("sumy", "sumy"),
        new("chernihiv", "chernihiv", "chernigov"),
        new("kropyvnytskyi", "kropyvnytskyi", "kropyvnytskyy", "kirovohrad", "kirovograd")
    ];

    private static readonly Dictionary<string, City> ByAnySlug = BuildIndex();

    /// <summary>
    /// Код міста для адреси сайту. Невідоме місто лишається як є: Work.ua і Robota.ua для більшості міст
    /// пишуть той самий код, тож це краще, ніж шукати по всій Україні.
    /// </summary>
    public static string? For(JobSource site, string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        string key = slug.Trim().ToLowerInvariant();
        if (!ByAnySlug.TryGetValue(key, out City? city))
        {
            return key;
        }

        return site switch
        {
            JobSource.WorkUa => city.WorkUa,
            JobSource.RobotaUa => city.RobotaUa,
            _ => key
        };
    }

    private static Dictionary<string, City> BuildIndex()
    {
        Dictionary<string, City> index = new(StringComparer.Ordinal);
        foreach (City city in Cities)
        {
            foreach (string slug in city.Aliases.Append(city.WorkUa).Append(city.RobotaUa))
            {
                index.TryAdd(slug, city);
            }
        }

        return index;
    }
}
