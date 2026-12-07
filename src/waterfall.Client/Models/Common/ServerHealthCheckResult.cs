// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

namespace Waterfall.Client.Models.Common;

/// <summary>
/// Результат перевірки доступності Waterfall API через GET /health/live.
/// </summary>
public sealed record ServerHealthCheckResult(bool IsReachable, string Message);
