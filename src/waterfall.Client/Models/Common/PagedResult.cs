// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Common;

/// <summary>
/// Пагінована відповідь API. Метадані (TotalPages, HasNextPage…) приходять від сервера як є.
/// </summary>
/// <typeparam name="T">Тип елементів сторінки.</typeparam>
public record PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }
    public bool HasPreviousPage { get; init; }
    public bool HasNextPage { get; init; }

    /// <summary>Відповідь повернуто зі Stale-Cache через недоступність БД (REL-001).</summary>
    public bool IsStaleCache { get; init; }

    /// <summary>Час останнього оновлення знімка каталогу (REL-001).</summary>
    public DateTimeOffset? LastRefreshedAt { get; init; }
}
