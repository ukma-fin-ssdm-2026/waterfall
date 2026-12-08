// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.ComponentModel.DataAnnotations;

namespace Waterfall.Services.Models.Auth;

/// <summary>Тіло POST /api/v1/auth/refresh та POST /api/v1/auth/logout (THR-02).</summary>
public record RefreshRequest
{
    [Required]
    public string RefreshToken { get; init; } = string.Empty;
}
