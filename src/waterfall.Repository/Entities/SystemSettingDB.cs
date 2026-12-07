using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Waterfall.Repository.Entities;

/// <summary>
/// Єдиний рядок системних налаштувань сервера (фоновий збір вакансій, секція Ingestion).
/// Зберігається в БД замість локального файлу appsettings.Admin.json, щоб налаштування не губилися
/// на ефемерних файлових системах і були спільними для всіх інстансів API.
/// </summary>
[Table("SystemSettings")]
public class SystemSettingDB
{
    public const int SingletonId = 1;

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; } = SingletonId;

    public bool BackgroundParsingEnabled { get; set; }

    public TimeSpan Interval { get; set; }

    public int DouPages { get; set; }

    public int WorkUaPages { get; set; }

    public int RobotaUaPages { get; set; }

    public int DjinniPages { get; set; }

    public TimeSpan RequestDelay { get; set; }

    public DateTimeOffset ModifiedAt { get; set; } = DateTimeOffset.UtcNow;

    [MaxLength(128)]
    public string? ModifiedBy { get; set; }
}
