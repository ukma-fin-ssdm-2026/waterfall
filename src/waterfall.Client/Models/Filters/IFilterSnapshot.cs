// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Filters;

/// <summary>Версійований знімок фільтрів, який можна безпечно прочитати зі сховища (REL-002).</summary>
public interface IFilterSnapshot
{
    int Version { get; }
}
