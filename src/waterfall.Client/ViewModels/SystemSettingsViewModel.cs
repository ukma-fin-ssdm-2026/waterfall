// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: налаштування фонового збору читаються й зберігаються через сервер (GET/PUT /api/v1/admin/settings) і видимі лише ролі Admin; перевірено: тести SystemSettingsViewModelTests, самоперевірка автора (§8)

using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.SystemSettings;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Модель представлення вкладки «Системні налаштування».
/// Фоновий збір вакансій (увімкнення та інтервал) — налаштування сервера: їх бачить і змінює лише адміністратор,
/// а сервер сам перевіряє роль. Синхронізація локальної бази доступна кожному користувачу.
/// </summary>
public partial class SystemSettingsViewModel : ObservableObject
{
    private static readonly Dictionary<string, string> IntervalMapping = new()
    {
        ["00:15:00"] = "15 хвилин (00:15:00)",
        ["00:30:00"] = "30 хвилин (00:30:00)",
        ["01:00:00"] = "1 година (01:00:00)",
        ["02:00:00"] = "2 години (02:00:00)",
        ["04:00:00"] = "4 години (04:00:00)",
        ["06:00:00"] = "6 годин (06:00:00)",
        ["12:00:00"] = "12 годин (12:00:00)",
        // Добу TimeSpan записує як «1.00:00:00»: «24:00:00» .NET читає як 24 дні
        [OneDayInterval] = "24 години (1.00:00:00)"
    };

    private const string OneDayInterval = "1.00:00:00";
    private const string DefaultInterval = "00:30:00";

    private readonly IHttpGatewayService? _gateway;
    private readonly IAuthTokenStore? _tokens;
    private readonly ILocalVacancyStore? _localVacancyStore;
    private readonly IVacancySyncService? _vacancySyncService;
    private readonly IDistanceCalculatorService? _distanceService;
    private readonly IMessenger? _messenger;
    private readonly IApiEndpointStore? _apiEndpointStore;
    private readonly ILocalAiConfigStore? _localAiConfigStore;

    // Що зараз на сервері: автозбереження сторінки не надсилає ті самі значення вдруге.
    // Повний запит (усі поля), бо PUT — повна заміна ресурсу.
    private UpdateSystemSettingsRequest? _serverState;

    public SystemSettingsViewModel()
        : this(null, null, null, null)
    {
    }

    public SystemSettingsViewModel(
        IHttpGatewayService? gateway,
        IAuthTokenStore? tokens,
        ILocalVacancyStore? localVacancyStore,
        IVacancySyncService? vacancySyncService,
        IDistanceCalculatorService? distanceService = null,
        IMessenger? messenger = null,
        IApiEndpointStore? apiEndpointStore = null,
        ILocalAiConfigStore? localAiConfigStore = null)
    {
        _gateway = gateway;
        _tokens = tokens;
        _localVacancyStore = localVacancyStore;
        _vacancySyncService = vacancySyncService;
        _distanceService = distanceService;
        _messenger = messenger;
        _apiEndpointStore = apiEndpointStore;
        _localAiConfigStore = localAiConfigStore;
        IntervalOptions = new ObservableCollection<string>(IntervalMapping.Values);

        SyncServerUrlFromStore();
        SyncLocalAiFieldsFromStore();
        if (_apiEndpointStore is not null)
        {
            _apiEndpointStore.BaseAddressChanged += OnEndpointBaseAddressChanged;
            _apiEndpointStore.OfflineModeChanged += OnEndpointOfflineModeChanged;
        }

        // Вхід чи вихід, поки вкладка відкрита, змінює роль: перечитуємо, що показувати
        messenger?.Register<SystemSettingsViewModel, UserAuthStateChangedMessage>(this, static (vm, message) =>
        {
            _ = message;
            _ = vm.LoadServerSettingsAsync();
        });
    }

    public ObservableCollection<string> IntervalOptions { get; }

    /// <summary>Чи увійшов адміністратор: лише він бачить і змінює налаштування фонового збору.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotAdmin))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    private bool _isAdmin;

    public bool IsNotAdmin => !IsAdmin;

    /// <summary>Прапорець фонового збору на сервері (за замовчуванням вимкнено).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabelText))]
    [NotifyPropertyChangedFor(nameof(ParsingStatusBadgeText))]
    private bool _isBackgroundParsingEnabled;

    /// <summary>Інтервал збору у форматі TimeSpan (напр. "00:30:00").</summary>
    [ObservableProperty]
    private string _selectedInterval = DefaultInterval;

    /// <summary>Відображуваний рядок інтервалу для Picker у MAUI UI.</summary>
    [ObservableProperty]
    private string _selectedIntervalDisplay = IntervalMapping[DefaultInterval];

    [ObservableProperty]
    private int _douPages = 1;

    [ObservableProperty]
    private int _workUaPages = 3;

    [ObservableProperty]
    private int _robotaUaPages = 1;

    [ObservableProperty]
    private int _djinniPages = 3;

    [ObservableProperty]
    private string _requestDelay = "00:00:02";

    /// <summary>Пауза між запитами в секундах (редаговане поле; мінімум 0,5).</summary>
    [ObservableProperty]
    private string _requestDelaySecondsText = "2";

    /// <summary>Де зберігаються налаштування: на сервері, у файлі поверх appsettings.json.</summary>
    [ObservableProperty]
    private string _configFilePath = "сервер, таблиця SystemSettings";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isSuccessStatus;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    private bool _isSaving;

    [ObservableProperty]
    private int _localVacanciesCount;

    [ObservableProperty]
    private int _unsyncedVacanciesCount;

    [ObservableProperty]
    private string _lastVacancySyncText = "Ще не синхронізовано";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncDatabasesNowCommand))]
    private bool _isSyncingDatabases;

    /// <summary>Поле введення базової адреси Waterfall API.</summary>
    [ObservableProperty]
    private string _serverUrlInput = string.Empty;

    /// <summary>Поточна активна базова адреса API (без кінцевого «/»).</summary>
    [ObservableProperty]
    private string _currentServerUrlDisplay = string.Empty;

    /// <summary>Чи задано користувацьку адресу API (відмінну від типової для платформи).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResetServerUrl))]
    [NotifyCanExecuteChangedFor(nameof(ResetServerUrlCommand))]
    private bool _isCustomServerUrl;

    /// <summary>Повідомлення статусу перевірки або збереження адреси сервера.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasServerStatusMessage))]
    [NotifyPropertyChangedFor(nameof(ShowServerSuccessBanner))]
    [NotifyPropertyChangedFor(nameof(ShowServerErrorBanner))]
    private string? _serverStatusMessage;

    /// <summary>Чи є повідомлення статусу сервера успішним.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowServerSuccessBanner))]
    [NotifyPropertyChangedFor(nameof(ShowServerErrorBanner))]
    private bool _isServerStatusSuccess;

    /// <summary>Чи увімкнено явний офлайн-режим (без підключення до Waterfall API).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnlineMode))]
    public partial bool IsOfflineMode { get; set; }

    public bool IsOnlineMode => !IsOfflineMode;

    /// <summary>OpenAI-сумісний Base URL для BYOK ШІ в офлайн-режимі.</summary>
    [ObservableProperty]
    public partial string AiBaseUrlInput { get; set; } = ILocalAiConfigStore.DefaultBaseUrl;

    /// <summary>Назва моделі для BYOK ШІ в офлайн-режимі.</summary>
    [ObservableProperty]
    public partial string AiModelInput { get; set; } = ILocalAiConfigStore.DefaultModel;

    /// <summary>Поле введення нового API-ключа (очищається одразу після збереження).</summary>
    [ObservableProperty]
    public partial string AiApiKeyInput { get; set; } = string.Empty;

    /// <summary>Чи збережено API-ключ у захищеному сховищі.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiApiKeyPlaceholder))]
    [NotifyPropertyChangedFor(nameof(AiStatusBadgeText))]
    public partial bool HasSavedAiApiKey { get; set; }

    /// <summary>Повідомлення статусу збереження налаштувань BYOK ШІ.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAiStatusMessage))]
    [NotifyPropertyChangedFor(nameof(ShowAiSuccessBanner))]
    [NotifyPropertyChangedFor(nameof(ShowAiErrorBanner))]
    public partial string? AiStatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAiSuccessBanner))]
    [NotifyPropertyChangedFor(nameof(ShowAiErrorBanner))]
    public partial bool IsAiStatusSuccess { get; set; }

    public bool HasAiStatusMessage => !string.IsNullOrWhiteSpace(AiStatusMessage);

    public bool ShowAiSuccessBanner => HasAiStatusMessage && IsAiStatusSuccess;

    public bool ShowAiErrorBanner => HasAiStatusMessage && !IsAiStatusSuccess;

    public string AiApiKeyPlaceholder => HasSavedAiApiKey
        ? "Збережено (введіть новий, щоб замінити)"
        : "sk-... (необов'язково для localhost)";

    public string AiStatusBadgeText => HasSavedAiApiKey ? "Ключ збережено" : "Не налаштовано";

    /// <summary>Чи триває перевірка доступності сервера перед збереженням.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResetServerUrl))]
    [NotifyCanExecuteChangedFor(nameof(SaveServerUrlCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetServerUrlCommand))]
    private bool _isTestingServerConnection;

    public bool HasServerStatusMessage => !string.IsNullOrWhiteSpace(ServerStatusMessage);

    public bool ShowServerSuccessBanner => HasServerStatusMessage && IsServerStatusSuccess;

    public bool ShowServerErrorBanner => HasServerStatusMessage && !IsServerStatusSuccess;

    public bool CanResetServerUrl => !IsTestingServerConnection;

    public string ServerUrlPlaceholder => _apiEndpointStore?.DefaultBaseAddress.AbsoluteUri.TrimEnd('/') ?? "http://localhost:3000";

    public string ServerUrlHint => _apiEndpointStore?.RestrictRemoteCleartextHttp == true
        ? "Для віддаленого сервера або Cloudflare Tunnel використовуйте https://..."
        : "Наприклад, http://localhost:3000 або https://example.trycloudflare.com";

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public string StatusLabelText => IsBackgroundParsingEnabled ? "Увімкнено" : "Вимкнено";

    public string ParsingStatusBadgeText => IsBackgroundParsingEnabled
        ? $"Активно ({ExtractShortInterval(SelectedInterval)})"
        : "Вимкнено";

    /// <summary>
    /// Визначає роль за токеном і, якщо це адміністратор, читає налаштування з сервера.
    /// Роль із токена лише вирішує, що показати: зберегти без ролі Admin однаково не дасть сервер.
    /// </summary>
    public async Task LoadServerSettingsAsync(CancellationToken ct = default)
    {
        string? token = _tokens is null ? null : await _tokens.GetTokenAsync(ct);
        AuthSession? session = token is null ? null : AuthSession.FromToken(token);
        IsAdmin = session is { Role: UserRole.Admin };
        if (!IsAdmin || _gateway is null)
        {
            return;
        }

        try
        {
            Apply(await _gateway.GetSystemSettingsAsync(ct));
        }
        catch (ApiException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            // Токен застарів або роль змінилася на сервері: показуємо те саме, що й звичайному користувачу
            IsAdmin = false;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            StatusMessage = $"Не вдалося отримати налаштування з сервера: {ex.Message}";
            IsSuccessStatus = false;
        }
    }

    /// <summary>Зберігає всі налаштування фонового збору на сервері.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveSettings))]
    public async Task SaveSettingsAsync()
    {
        // Сторінка зберігає автоматично при кожній зміні, тож перевіряємо роль і тут, а не лише в CanExecute
        if (!IsAdmin)
        {
            return;
        }

        if (_gateway is null)
        {
            StatusMessage = "Немає з'єднання з сервером: налаштування не збережено.";
            IsSuccessStatus = false;
            return;
        }

        if (!TimeSpan.TryParseExact(SelectedInterval, "c", CultureInfo.InvariantCulture, out TimeSpan interval))
        {
            StatusMessage = $"Невідомий інтервал «{SelectedInterval}».";
            IsSuccessStatus = false;
            return;
        }

        if (!double.TryParse(RequestDelaySecondsText, NumberStyles.Float, CultureInfo.InvariantCulture, out double delaySeconds)
            || delaySeconds < 0.5)
        {
            StatusMessage = "Затримка — число секунд, не менше 0,5.";
            IsSuccessStatus = false;
            return;
        }

        UpdateSystemSettingsRequest request = new()
        {
            BackgroundParsingEnabled = IsBackgroundParsingEnabled,
            Interval = interval,
            DjinniPages = DjinniPages,
            WorkUaPages = WorkUaPages,
            RobotaUaPages = RobotaUaPages,
            DouPages = DouPages,
            RequestDelay = TimeSpan.FromSeconds(delaySeconds)
        };

        if (request == _serverState)
        {
            return;
        }

        IsSaving = true;
        try
        {
            SystemSettingsDto saved = await _gateway.UpdateSystemSettingsAsync(request);
            Apply(saved);
            // Сервер перечитує Enabled одразу, а інтервал бере лише при старті фонового збору
            StatusMessage = "Налаштування збережено на сервері (новий інтервал — після перезапуску сервера)";
            IsSuccessStatus = true;
        }
        catch (ApiException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            IsAdmin = false;
            StatusMessage = "Змінювати системні налаштування може лише адміністратор.";
            IsSuccessStatus = false;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            StatusMessage = $"Не вдалося зберегти налаштування: {ex.Message}";
            IsSuccessStatus = false;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool CanSaveSettings() => IsAdmin && !IsSaving;

    /// <summary>Перемикає стан фонового збору (до збереження — лише на екрані).</summary>
    [RelayCommand]
    public void ToggleBackgroundParsing() => IsBackgroundParsingEnabled = !IsBackgroundParsingEnabled;

    /// <summary>Повертає на екрані значення за замовчуванням; на сервер — після «Зберегти».</summary>
    [RelayCommand]
    public void ResetToDefaults()
    {
        IsBackgroundParsingEnabled = false;
        SetInterval(DefaultInterval);
        DouPages = 1;
        WorkUaPages = 3;
        RobotaUaPages = 1;
        DjinniPages = 3;
        RequestDelay = "00:00:02";
        RequestDelaySecondsText = "2";
        _serverState = null;
        StatusMessage = "Значення за замовчуванням: фоновий збір вимкнено, 30 хв";
        IsSuccessStatus = true;
    }

    /// <summary>Ховає банер повідомлення, нічого не змінюючи.</summary>
    [RelayCommand]
    public void DismissStatus() => StatusMessage = null;

    /// <summary>Валідує, перевіряє доступність Waterfall API та застосовує нову адресу сервера без перезапуску.</summary>
    [RelayCommand(CanExecute = nameof(CanRunServerAction))]
    public async Task SaveServerUrlAsync()
    {
        if (_apiEndpointStore is null)
        {
            ServerStatusMessage = "Зміна адреси сервера недоступна в цій конфігурації.";
            IsServerStatusSuccess = false;
            return;
        }

        if (!ApiEndpointUrl.TryNormalize(ServerUrlInput, _apiEndpointStore.RestrictRemoteCleartextHttp, out Uri? candidate, out string? validationError))
        {
            ServerStatusMessage = validationError;
            IsServerStatusSuccess = false;
            return;
        }

        Uri previous = _apiEndpointStore.BaseAddress;
        if (ApiEndpointUrl.AreEquivalent(previous, candidate!))
        {
            SyncServerUrlFromStore();
            ServerStatusMessage = "Ця адреса сервера вже активна.";
            IsServerStatusSuccess = true;
            return;
        }

        if (_gateway is not null)
        {
            IsTestingServerConnection = true;
            try
            {
                ServerHealthCheckResult check = await _gateway.CheckServerHealthAsync(candidate!);
                if (!check.IsReachable)
                {
                    ServerStatusMessage = $"{check.Message} Адресу сервера не змінено.";
                    IsServerStatusSuccess = false;
                    return;
                }
            }
            finally
            {
                IsTestingServerConnection = false;
            }
        }

        bool hadToken = await ClearSessionAfterServerSwitchAsync();
        if (!_apiEndpointStore.TrySetBaseAddress(candidate!.AbsoluteUri, out _, out string? error))
        {
            ServerStatusMessage = error;
            IsServerStatusSuccess = false;
            return;
        }

        SyncServerUrlFromStore();
        ServerStatusMessage = hadToken
            ? "Адресу сервера збережено. Сесію попереднього сервера скинуто — увійдіть повторно."
            : "Адресу сервера збережено. Нові запити надсилаються на цей сервер.";
        IsServerStatusSuccess = true;
    }

    /// <summary>Повертає поле та адресу API до значення за замовчуванням для поточної платформи.</summary>
    [RelayCommand(CanExecute = nameof(CanResetServerUrl))]
    public async Task ResetServerUrlAsync()
    {
        if (_apiEndpointStore is null)
        {
            return;
        }

        Uri previous = _apiEndpointStore.BaseAddress;
        bool originWillChange = !ApiEndpointUrl.AreEquivalent(previous, _apiEndpointStore.DefaultBaseAddress);
        bool hadToken = originWillChange && await ClearSessionAfterServerSwitchAsync();
        _apiEndpointStore.ResetToDefault();
        SyncServerUrlFromStore();

        if (originWillChange)
        {
            ServerStatusMessage = hadToken
                ? "Повернуто адресу за замовчуванням. Сесію попереднього сервера скинуто."
                : "Повернуто адресу сервера за замовчуванням.";
            IsServerStatusSuccess = true;
            return;
        }

        ServerStatusMessage = null;
    }

    /// <summary>Перемикає явний офлайн-режим (без звернень до Waterfall API).</summary>
    public void SetOfflineMode(bool offline)
    {
        if (_apiEndpointStore is null)
        {
            IsOfflineMode = offline;
            return;
        }

        _apiEndpointStore.SetOfflineMode(offline);
        IsOfflineMode = _apiEndpointStore.IsOfflineMode;
        ServerStatusMessage = offline
            ? "Офлайн-режим увімкнено: використовується локальна БД, прямий збір DOU/Djinni та власний ШІ."
            : $"Онлайн-режим: активний сервер {_apiEndpointStore.DisplayBaseAddress}.";
        IsServerStatusSuccess = true;
    }

    /// <summary>Завантажує стан збереженого API-ключа BYOK ШІ із захищеного сховища.</summary>
    public async Task LoadLocalAiConfigAsync(CancellationToken ct = default)
    {
        if (_localAiConfigStore is null)
        {
            return;
        }

        await _localAiConfigStore.EnsureLoadedAsync(ct);
        SyncLocalAiFieldsFromStore();
    }

    /// <summary>Зберігає налаштування прямого (BYOK) ШІ-провайдера для офлайн-режиму.</summary>
    [RelayCommand]
    public async Task SaveLocalAiConfigAsync()
    {
        if (_localAiConfigStore is null)
        {
            AiStatusMessage = "Локальні налаштування ШІ недоступні в цій конфігурації.";
            IsAiStatusSuccess = false;
            return;
        }

        (bool ok, string? error) = await _localAiConfigStore.SaveAsync(AiBaseUrlInput, AiModelInput, AiApiKeyInput);
        if (!ok)
        {
            AiStatusMessage = error;
            IsAiStatusSuccess = false;
            return;
        }

        AiApiKeyInput = string.Empty;
        SyncLocalAiFieldsFromStore();
        AiStatusMessage = "Налаштування власного ШІ збережено.";
        IsAiStatusSuccess = true;
    }

    /// <summary>Очищає збережений API-ключ та повертає налаштування BYOK ШІ за замовчуванням.</summary>
    [RelayCommand]
    public async Task ClearLocalAiConfigAsync()
    {
        if (_localAiConfigStore is null)
        {
            return;
        }

        await _localAiConfigStore.ClearAsync();
        AiApiKeyInput = string.Empty;
        SyncLocalAiFieldsFromStore();
        AiStatusMessage = "Налаштування власного ШІ очищено.";
        IsAiStatusSuccess = true;
    }

    private bool CanRunServerAction() => !IsTestingServerConnection;

    private async Task<bool> ClearSessionAfterServerSwitchAsync()
    {
        bool hadToken = false;
        if (_tokens is not null)
        {
            hadToken = !string.IsNullOrWhiteSpace(await _tokens.GetTokenAsync())
                || !string.IsNullOrWhiteSpace(await _tokens.GetRefreshTokenAsync());
            await _tokens.ClearAsync();
        }

        IsAdmin = false;
        _serverState = null;
        _messenger?.Send(new UserAuthStateChangedMessage(false, null));
        return hadToken;
    }

    private void SyncServerUrlFromStore()
    {
        if (_apiEndpointStore is null)
        {
            CurrentServerUrlDisplay = "http://localhost:3000";
            ServerUrlInput = CurrentServerUrlDisplay;
            IsCustomServerUrl = false;
            return;
        }

        CurrentServerUrlDisplay = _apiEndpointStore.DisplayBaseAddress;
        ServerUrlInput = CurrentServerUrlDisplay;
        IsCustomServerUrl = _apiEndpointStore.IsCustom;
        IsOfflineMode = _apiEndpointStore.IsOfflineMode;
    }

    private void SyncLocalAiFieldsFromStore()
    {
        if (_localAiConfigStore is null)
        {
            return;
        }

        AiBaseUrlInput = _localAiConfigStore.DisplayBaseUrl;
        AiModelInput = _localAiConfigStore.Model;
        HasSavedAiApiKey = _localAiConfigStore.HasApiKey;
    }

    private void OnEndpointBaseAddressChanged(object? sender, Uri uri)
    {
        CurrentServerUrlDisplay = uri.AbsoluteUri.TrimEnd('/');
        IsCustomServerUrl = _apiEndpointStore?.IsCustom ?? false;
    }

    private void OnEndpointOfflineModeChanged(object? sender, bool offline)
    {
        IsOfflineMode = offline;
    }

    public async Task RefreshSyncStatsAsync(CancellationToken ct = default)
    {
        if (_localVacancyStore is null)
        {
            return;
        }

        try
        {
            LocalVacancyStats stats = await _localVacancyStore.GetStatsAsync(ct);
            LocalVacanciesCount = stats.TotalCount;
            UnsyncedVacanciesCount = stats.UnsyncedCount;
            LastVacancySyncText = stats.LastSyncedAt.HasValue
                ? stats.LastSyncedAt.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                : "Ще не синхронізовано";
        }
        catch
        {
            // Ігноруємо помилку читання локальної статистики
        }
    }

    [RelayCommand(CanExecute = nameof(CanSyncDatabasesNow))]
    public async Task SyncDatabasesNowAsync()
    {
        if (_vacancySyncService is null)
        {
            StatusMessage = "Сервіс синхронізації бази вакансій не налаштовано.";
            IsSuccessStatus = false;
            return;
        }

        IsSyncingDatabases = true;
        try
        {
            VacancySyncResult result = await _vacancySyncService.SyncWithServerAsync(fullSync: true);
            int geoSynced = 0;
            if (_distanceService is GeoDistanceService geoService)
            {
                geoSynced = await geoService.SyncWithServerAsync();
            }

            await RefreshSyncStatsAsync();
            if (result.Succeeded)
            {
                StatusMessage = $"Синхронізовано: отримано {result.DownloadedFromServer} (нових: {result.AddedLocally}), геокеш: {geoSynced}";
                IsSuccessStatus = true;
            }
            else
            {
                StatusMessage = $"Помилка синхронізації: {result.ErrorMessage}";
                IsSuccessStatus = false;
            }
        }
        finally
        {
            IsSyncingDatabases = false;
        }
    }

    private bool CanSyncDatabasesNow() => !IsSyncingDatabases;

    partial void OnSelectedIntervalDisplayChanged(string value)
    {
        foreach (KeyValuePair<string, string> kvp in IntervalMapping)
        {
            if (string.Equals(kvp.Value, value, StringComparison.OrdinalIgnoreCase))
            {
                SelectedInterval = kvp.Key;
                return;
            }
        }

        SelectedInterval = value;
    }

    partial void OnSelectedIntervalChanged(string value)
    {
        OnPropertyChanged(nameof(ParsingStatusBadgeText));
    }

    private void Apply(SystemSettingsDto settings)
    {
        IsBackgroundParsingEnabled = settings.BackgroundParsingEnabled;
        SetInterval(settings.Interval.ToString("c", CultureInfo.InvariantCulture));
        DjinniPages = settings.DjinniPages;
        WorkUaPages = settings.WorkUaPages;
        RobotaUaPages = settings.RobotaUaPages;
        DouPages = settings.DouPages;
        RequestDelay = settings.RequestDelay.ToString("c", CultureInfo.InvariantCulture);
        RequestDelaySecondsText = settings.RequestDelay.TotalSeconds.ToString(CultureInfo.InvariantCulture);
        _serverState = new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = settings.BackgroundParsingEnabled,
            Interval = settings.Interval,
            DjinniPages = settings.DjinniPages,
            WorkUaPages = settings.WorkUaPages,
            RobotaUaPages = settings.RobotaUaPages,
            DouPages = settings.DouPages,
            RequestDelay = settings.RequestDelay
        };
    }

    private void SetInterval(string interval)
    {
        SelectedInterval = interval;
        if (IntervalMapping.TryGetValue(interval, out string? display))
        {
            SelectedIntervalDisplay = display;
            return;
        }

        // Значення не з нашого списку (наприклад, задане вручну на сервері) показуємо як є
        string custom = $"{interval} (інтервал)";
        if (!IntervalOptions.Contains(custom))
        {
            IntervalOptions.Add(custom);
        }

        SelectedIntervalDisplay = custom;
        SelectedInterval = interval;
    }

    private static string ExtractShortInterval(string interval)
    {
        return interval switch
        {
            "00:15:00" => "15 хв",
            "00:30:00" => "30 хв",
            "01:00:00" => "1 год",
            "02:00:00" => "2 год",
            "04:00:00" => "4 год",
            "06:00:00" => "6 год",
            "12:00:00" => "12 год",
            OneDayInterval => "24 год",
            _ => interval
        };
    }
}
