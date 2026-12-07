// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Повідомлення про успішне відновлення прогресу з файлу (FR-013).
/// Інші вкладки можуть позначити свої дані застарілими, бо імпорт змінює серверні дані без участі UI.
/// </summary>
/// <param name="SavedImported">Скільки нових збережених вакансій додано.</param>
/// <param name="SearchesImported">Скільки нових пошукових запитів додано.</param>
/// <param name="ViewsImported">Скільки нових переглядів додано.</param>
public sealed record UserProgressImportedMessage(
    int SavedImported,
    int SearchesImported,
    int ViewsImported);
