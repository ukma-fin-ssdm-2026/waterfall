// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Waterfall.Client.Helpers;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Services;

namespace Waterfall.Client.ViewModels;

/// <summary>
/// Вкладка «Вхід»: вхід / реєстрація (з вибором ролі), стан «увійшли як…» та вихід.
/// </summary>
/// <remarks>
/// Локальна перевірка дублює правила сервера (#67), щоб не робити зайвий запит:
/// реєстрація — пароль 12–32 символи з цифрою; вхід — лише непорожній пароль
/// (політику навмисно не розкриваємо на вході, THR-01). Остаточно перевіряє сервер.
/// </remarks>
public partial class LoginViewModel : ObservableObject
{
    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 32;

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    private readonly IHttpGatewayService _gateway;
    private readonly IAuthTokenStore _tokens;
    private readonly TimeProvider _time;
    private readonly IDistanceCalculatorService? _distanceService;
    private readonly IMessenger? _messenger;
    private readonly IAddressAutocompleteService? _autocompleteService;
    private readonly IFileDialogService? _fileDialog;
    private readonly IApiEndpointStore? _apiEndpointStore;
    private readonly INavigationService? _navigation;
    private readonly ILocalSavedVacancyStore? _savedStore;
    private readonly ISavedFavoritesSyncService? _favoritesSync;
    private CancellationTokenSource? _autocompleteCts;
    private bool _isSelectingSuggestion;
    private bool _restoreStarted;

    public LoginViewModel(
        IHttpGatewayService gateway,
        IAuthTokenStore tokens,
        TimeProvider time,
        IDistanceCalculatorService? distanceService = null,
        IMessenger? messenger = null,
        IAddressAutocompleteService? autocompleteService = null,
        IFileDialogService? fileDialog = null,
        IApiEndpointStore? apiEndpointStore = null,
        INavigationService? navigation = null,
        ILocalSavedVacancyStore? savedStore = null,
        ISavedFavoritesSyncService? favoritesSync = null)
    {
        _gateway = gateway;
        _tokens = tokens;
        _time = time;
        _distanceService = distanceService;
        _messenger = messenger;
        _autocompleteService = autocompleteService;
        _fileDialog = fileDialog;
        _apiEndpointStore = apiEndpointStore;
        _navigation = navigation;
        _savedStore = savedStore;
        _favoritesSync = favoritesSync;
        CurrentServerUrl = _apiEndpointStore?.DisplayBaseAddress ?? string.Empty;
        IsOfflineMode = _apiEndpointStore?.IsOfflineMode == true;
        SelectedRole = Roles[0];
        // Адреса не відображається і не підтягується, поки користувач не увійшов у систему (завантажується з БД після входу)
        UserAddress = string.Empty;
        if (_distanceService is not null)
        {
            _distanceService.UserAddress = null;
        }

        if (_apiEndpointStore is not null)
        {
            _apiEndpointStore.BaseAddressChanged += OnApiBaseAddressChanged;
            _apiEndpointStore.OfflineModeChanged += OnOfflineModeChanged;
        }

        _messenger?.Register<VacancySaveChangedMessage>(this, (r, m) =>
        {
            if (r is LoginViewModel vm && vm.IsLoggedIn && vm.Session?.Role == UserRole.JobSeeker)
            {
                _ = vm.OnVacancySaveChangedAsync(m);
            }
        });

        _messenger?.Register<LoginViewModel, UserAuthStateChangedMessage>(this, static (vm, message) =>
        {
            if (!message.IsLoggedIn && vm.Session is not null)
            {
                vm.ResetLocalSessionState();
            }
        });
    }

    /// <summary>
    /// Ролі для вибору при реєстрації (обирає сам користувач, FR-008).
    /// </summary>
    public IReadOnlyList<RoleOption> Roles { get; } =
    [
        new(UserRole.JobSeeker, "Шукач роботи"),
        new(UserRole.Analyst, "Аналітик ринку")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(SubmitText), nameof(SwitchModeText), nameof(PasswordHint))]
    public partial bool IsRegisterMode { get; set; }

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RoleOption SelectedRole { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoggedIn), nameof(IsLoggedOut), nameof(UserEmail), nameof(UserRoleText), nameof(SessionText))]
    public partial AuthSession? Session { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ServerStatusSummary))]
    public partial string CurrentServerUrl { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ServerStatusSummary))]
    public partial bool IsOfflineMode { get; private set; }

    public string ServerStatusSummary => IsOfflineMode
        ? "Режим: Офлайн (локальний)"
        : $"Сервер: {CurrentServerUrl}";

    public bool HasServerSettingsShortcut => _apiEndpointStore is not null && _navigation is not null;

    public bool HasError => ErrorMessage is not null;
    public bool IsLoggedIn => Session is not null;
    public bool IsLoggedOut => Session is null;

    public string FormTitle => IsRegisterMode ? "Реєстрація" : "Вхід";
    public string SubmitText => IsRegisterMode ? "Зареєструватися" : "Увійти";
    public string SwitchModeText => IsRegisterMode ? "Вже маєте обліковий запис? Увійти" : "Немає облікового запису? Зареєструватися";

    public string? PasswordHint => IsRegisterMode
        ? $"Від {PasswordMinLength} до {PasswordMaxLength} символів, хоча б одна цифра"
        : null;

    public string UserEmail => Session?.Email ?? string.Empty;
    public string UserRoleText => Session?.Role switch
    {
        UserRole.JobSeeker => "Шукач роботи",
        UserRole.Analyst => "Аналітик ринку",
        UserRole.Admin => "Адміністратор",
        _ => string.Empty
    };

    public string SessionText => Session is null
        ? string.Empty
        : $"Сесія дійсна до {Session.ExpiresAt.ToLocalTime().ToString("HH:mm", Uk)}";

    // ===== Особиста статистика користувача (FR-007, US-008) =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivity), nameof(HasNoActivity))]
    public partial int SavedVacanciesCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivity), nameof(HasNoActivity))]
    public partial int TotalSearches { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingStats { get; set; }

    public ObservableCollection<string> RecentSearches { get; } = [];

    public ObservableCollection<string> TopTechnologies { get; } = [];

    public ObservableCollection<string> TopCategories { get; } = [];

    public bool HasActivity => SavedVacanciesCount > 0 || TotalSearches > 0 || RecentSearches.Count > 0 || TopTechnologies.Count > 0;
    public bool HasNoActivity => !HasActivity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial string? StatusMessage { get; set; }

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    [ObservableProperty]
    public partial string UserAddress { get; set; } = string.Empty;

    public ObservableCollection<string> AddressSuggestions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    public partial bool IsLoadingSuggestions { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCoordinates), nameof(CoordinatesDisplay))]
    public partial double? SelectedLatitude { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCoordinates), nameof(CoordinatesDisplay))]
    public partial double? SelectedLongitude { get; set; }

    [ObservableProperty]
    public partial string SelectedAddressDisplay { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MapHtml { get; set; } = string.Empty;

    public bool HasSelectedCoordinates => SelectedLatitude.HasValue && SelectedLongitude.HasValue;

    public string CoordinatesDisplay => HasSelectedCoordinates
        ? string.Format(CultureInfo.InvariantCulture, "{0:F4}, {1:F4}", SelectedLatitude, SelectedLongitude)
        : string.Empty;

    public bool HasSuggestions => AddressSuggestions.Count > 0;

    partial void OnUserAddressChanged(string value)
    {
        if (_isSelectingSuggestion)
        {
            return;
        }

        _ = TriggerAutocompleteDebouncedAsync(value);
    }

    private async Task TriggerAutocompleteDebouncedAsync(string query)
    {
        _autocompleteCts?.Cancel();
        _autocompleteCts?.Dispose();
        _autocompleteCts = new CancellationTokenSource();
        CancellationToken ct = _autocompleteCts.Token;

        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 3 || _autocompleteService is null)
        {
            AddressSuggestions.Clear();
            OnPropertyChanged(nameof(HasSuggestions));
            return;
        }

        try
        {
            await Task.Delay(1000, ct);
            IsLoadingSuggestions = true;
            IReadOnlyList<string> suggestions = await _autocompleteService.GetSuggestionsAsync(query, ct);

            AddressSuggestions.Clear();
            foreach (string s in suggestions)
            {
                AddressSuggestions.Add(s);
            }
            OnPropertyChanged(nameof(HasSuggestions));
        }
        catch (OperationCanceledException)
        {
            // Скасовано новим вводом
        }
        catch
        {
            AddressSuggestions.Clear();
            OnPropertyChanged(nameof(HasSuggestions));
        }
        finally
        {
            IsLoadingSuggestions = false;
        }
    }

    [RelayCommand]
    public void SelectAddressSuggestion(string suggestion)
    {
        _isSelectingSuggestion = true;
        UserAddress = suggestion;
        AddressSuggestions.Clear();
        OnPropertyChanged(nameof(HasSuggestions));
        _isSelectingSuggestion = false;

        _ = UpdateMapForAddressAsync(suggestion, CancellationToken.None);
    }

    [RelayCommand]
    public void CloseSuggestions()
    {
        AddressSuggestions.Clear();
        OnPropertyChanged(nameof(HasSuggestions));
    }

    public void SetSelectedCoordinates(double lat, double lon, string address)
    {
        SelectedLatitude = lat;
        SelectedLongitude = lon;
        SelectedAddressDisplay = address;
        MapHtml = MapHtmlHelper.GenerateMapHtml(lat, lon, address);
    }

    public void ClearSelectedCoordinates()
    {
        SelectedLatitude = null;
        SelectedLongitude = null;
        SelectedAddressDisplay = string.Empty;
        MapHtml = string.Empty;
    }

    public async Task UpdateMapForAddressAsync(string? address, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Trim().Length < 3)
        {
            ClearSelectedCoordinates();
            return;
        }

        (double Lat, double Lon)? coords = null;
        if (_distanceService != null)
        {
            coords = await _distanceService.ResolveCoordinatesAsync(address, ct);
        }

        if (coords == null && _gateway != null)
        {
            try
            {
                var serverCoords = await _gateway.GetCoordinatesAsync(address, ct);
                if (serverCoords != null)
                {
                    coords = (serverCoords.Latitude, serverCoords.Longitude);
                }
            }
            catch
            {
                // Fallback нижче
            }
        }

        coords ??= GeoDistanceService.LookupKnownLocation(GeoDistanceService.NormalizeAddressKey(address));

        if (coords.HasValue)
        {
            SetSelectedCoordinates(coords.Value.Lat, coords.Value.Lon, address);
        }
        else
        {
            ClearSelectedCoordinates();
        }
    }

    [RelayCommand]
    private async Task SaveAddressAsync()
    {
        if (_distanceService is not null)
        {
            _distanceService.UserAddress = UserAddress;
        }

        if (IsLoggedIn)
        {
            try
            {
                await _gateway.SaveProfileAddressAsync(UserAddress);
            }
            catch
            {
                // Офлайн
            }
        }

        _messenger?.Send(new UserAddressChangedMessage(UserAddress));
        StatusMessage = "Адресу збережено! Відстань до вакансій оновлено.";
        await UpdateMapForAddressAsync(UserAddress, CancellationToken.None);
    }

    public async Task LoadProfileAddressAsync()
    {
        try
        {
            string? address = await _gateway.GetProfileAddressAsync();
            if (!string.IsNullOrWhiteSpace(address))
            {
                UserAddress = address;
                if (_distanceService is not null)
                {
                    _distanceService.UserAddress = address;
                }
                _messenger?.Send(new UserAddressChangedMessage(address));
                await UpdateMapForAddressAsync(address, CancellationToken.None);
            }
            else
            {
                UserAddress = string.Empty;
                ClearSelectedCoordinates();
                if (_distanceService is not null)
                {
                    _distanceService.UserAddress = null;
                }
                _messenger?.Send(new UserAddressChangedMessage(null));
            }
        }
        catch
        {
            // Офлайн
        }
    }

    // ===== Особиста статистика активності (FR-007, US-008) =====

    public async Task OnVacancySaveChangedAsync(VacancySaveChangedMessage message)
    {
        SavedVacanciesCount = Math.Max(0, SavedVacanciesCount + (message.IsSaved ? 1 : -1));
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(HasNoActivity));
        await LoadPersonalStatsAsync();
    }

    [RelayCommand]
    public async Task LoadPersonalStatsAsync()
    {
        if (!IsLoggedIn || Session?.Role != UserRole.JobSeeker)
        {
            return;
        }

        IsLoadingStats = true;
        try
        {
            Waterfall.Client.Models.Profile.UserStatsDto? stats = await _gateway.GetPersonalStatsAsync();
            if (stats is not null)
            {
                SavedVacanciesCount = stats.SavedVacanciesCount;
                TotalSearches = stats.TotalSearches;

                RecentSearches.Clear();
                foreach (string query in stats.RecentSearches)
                {
                    RecentSearches.Add(query);
                }

                TopTechnologies.Clear();
                foreach (var tech in stats.TopTechnologies)
                {
                    TopTechnologies.Add($"{tech.Name} ({tech.Count})");
                }

                TopCategories.Clear();
                foreach (var cat in stats.TopCategories)
                {
                    TopCategories.Add($"{cat.Name} ({cat.Count})");
                }

                OnPropertyChanged(nameof(HasActivity));
                OnPropertyChanged(nameof(HasNoActivity));
            }
        }
        catch
        {
            // Офлайн
        }
        finally
        {
            IsLoadingStats = false;
        }
    }

    [RelayCommand]
    private async Task ClearRecentSearchesAsync()
    {
        bool ok = await _gateway.ClearSearchHistoryAsync();
        if (ok)
        {
            RecentSearches.Clear();
            TotalSearches = 0;
            OnPropertyChanged(nameof(HasActivity));
            OnPropertyChanged(nameof(HasNoActivity));
            StatusMessage = "Історію пошукових запитів очищено.";
        }
    }

    // ===== Імпорт та експорт прогресу/статистики (FR-013) =====

    private static string DefaultProgressPath()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Waterfall");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "profile_backup.json");
    }

    [RelayCommand]
    private async Task ExportProgressAsync()
    {
        if (!IsLoggedIn)
        {
            StatusMessage = "Спочатку увійдіть у систему, щоб експортувати прогрес.";
            return;
        }

        string? path = _fileDialog is not null
            ? await _fileDialog.PickJsonFileToSaveAsync("profile_backup.json", CancellationToken.None)
            : DefaultProgressPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await ExportProgressToAsync(path);
    }

    /// <summary>Експорт у заданий шлях; публічний для тестів без нативного діалогу.</summary>
    public async Task ExportProgressToAsync(string path)
    {
        try
        {
            UserProgressBackupDto backup = await _gateway.ExportProgressAsync(CancellationToken.None);
            backup = await MergeLocalPendingFavoritesAsync(backup);
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(backup, ClientJsonContext.Default.UserProgressBackupDto);
            await File.WriteAllTextAsync(path, json, CancellationToken.None);
            StatusMessage = $"Прогрес експортовано у {path}.";
        }
        catch (ApiException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (IOException ex)
        {
            StatusMessage = $"Не вдалося записати файл: {ex.Message}";
        }
    }

    /// <summary>
    /// Домішує локальні збереження (включно з несинхронізованими) у серверний знімок експорту:
    /// локальний намір новіший за останній pull, тому перемагає при збігу <c>VacancyId</c>.
    /// Best-effort: провал повертає знімок без змін.
    /// </summary>
    private async Task<UserProgressBackupDto> MergeLocalPendingFavoritesAsync(UserProgressBackupDto backup)
    {
        if (_savedStore is null || _favoritesSync is null)
        {
            return backup;
        }

        try
        {
            string ownerKey = await _favoritesSync.ResolveOwnerKeyAsync(CancellationToken.None);
            if (string.Equals(ownerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal))
            {
                return backup;
            }

            IReadOnlyList<LocalSavedVacancyEntry> local = await _savedStore.GetByOwnerAsync(ownerKey, CancellationToken.None);
            if (local.Count == 0)
            {
                return backup;
            }

            Dictionary<Guid, SavedVacancyBackupDto> merged = backup.SavedVacancies.ToDictionary(s => s.VacancyId);
            foreach (LocalSavedVacancyEntry entry in local)
            {
                if (merged.ContainsKey(entry.Favorite.VacancyId) && entry.Favorite.IsSynced)
                {
                    continue;
                }

                merged[entry.Favorite.VacancyId] = new SavedVacancyBackupDto
                {
                    VacancyId = entry.Favorite.VacancyId,
                    Notes = entry.Favorite.Notes,
                    SavedAt = entry.Favorite.SavedAt
                };
            }

            backup.SavedVacancies = [.. merged.Values.OrderByDescending(s => s.SavedAt)];
            return backup;
        }
        catch
        {
            return backup;
        }
    }

    [RelayCommand]
    private async Task ImportProgressAsync()    {
        if (_fileDialog is null)
        {
            return;
        }

        string? path = await _fileDialog.PickJsonFileToOpenAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await ImportProgressFromAsync(path);
    }

    /// <summary>Імпорт із заданого файлу; публічний для тестів без нативного діалогу.</summary>
    public async Task ImportProgressFromAsync(string path)
    {
        if (!IsLoggedIn)
        {
            StatusMessage = "Спочатку увійдіть у систему, щоб відновити прогрес.";
            return;
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, CancellationToken.None);
            UserProgressBackupDto? backup = JsonSerializer.Deserialize(json, ClientJsonContext.Default.UserProgressBackupDto);
            if (backup is null || backup.Version != 1)
            {
                StatusMessage = "Файл резервної копії має невідомий формат або версію.";
                return;
            }

            ImportProgressResultDto result = await _gateway.ImportProgressAsync(backup, CancellationToken.None);
            if (result.TotalImported > 0)
            {
                _messenger?.Send(new UserProgressImportedMessage(
                    result.SavedImported, result.SearchesImported, result.ViewsImported));
            }

            await LoadPersonalStatsAsync();
            StatusMessage = result.TotalImported == 0
                ? "У файлі не знайдено нових даних — профіль без змін."
                : $"Відновлено: збережених {result.SavedImported}, пошуків {result.SearchesImported}, переглядів {result.ViewsImported}.";
        }
        catch (JsonException)
        {
            StatusMessage = "Не вдалося прочитати файл резервної копії: пошкоджений JSON.";
        }
        catch (ApiException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (IOException ex)
        {
            StatusMessage = $"Не вдалося прочитати файл: {ex.Message}";
        }
    }

    /// <summary>
    /// Відкриття вкладки: відновити сесію зі збереженого токена (прострочений — видаляється).
    /// </summary>
    [RelayCommand]
    private async Task RestoreSessionAsync()
    {
        // Викликається з OnStart та OnAppearing: повторні активації вкладки не мають перезапускати відновлення.
        if (_restoreStarted)
        {
            return;
        }
        _restoreStarted = true;

        string? token;
        try
        {
            token = await _tokens.GetTokenAsync(CancellationToken.None);
        }
        catch
        {
            _restoreStarted = false;
            throw;
        }

        AuthSession? session = token is null ? null : AuthSession.FromToken(token);
        bool hadStoredToken = token is not null;

        if (session is not null && session.IsExpired(_time.GetUtcNow()))
        {
            // Access-JWT сплив: пробуємо оновити за refresh-токеном (THR-02) перед виходом.
            session = await TryRefreshSessionAsync();
        }

        if (session is null || session.IsExpired(_time.GetUtcNow()))
        {
            if (hadStoredToken)
            {
                await _tokens.ClearAsync();
            }

            Session = null;
            UserAddress = string.Empty;
            ClearSelectedCoordinates();
            SavedVacanciesCount = 0;
            TotalSearches = 0;
            RecentSearches.Clear();
            TopTechnologies.Clear();
            TopCategories.Clear();
            OnPropertyChanged(nameof(HasActivity));
            OnPropertyChanged(nameof(HasNoActivity));
            if (_distanceService is not null)
            {
                _distanceService.UserAddress = null;
            }
            _messenger?.Send(new UserAddressChangedMessage(null));
            _messenger?.Send(new UserAuthStateChangedMessage(false, null));
            return;
        }

        Session = session;
        _messenger?.Send(new UserAuthStateChangedMessage(true, session.Email));
        await LoadProfileAddressAsync();
        await LoadPersonalStatsAsync();
    }

    private async Task<AuthSession?> TryRefreshSessionAsync()
    {
        try
        {
            string? refreshToken = await _tokens.GetRefreshTokenAsync(CancellationToken.None);
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return null;
            }

            AuthResponse response = await _gateway.RefreshTokenAsync(refreshToken, CancellationToken.None);
            return AuthSession.FromResponse(response);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    [RelayCommand]
    private void SwitchMode()
    {
        IsRegisterMode = !IsRegisterMode;
        ErrorMessage = null;
    }

    [RelayCommand]
    private Task OpenServerSettingsAsync() => _navigation?.GoToSettingsAsync() ?? Task.CompletedTask;

    private void OnApiBaseAddressChanged(object? sender, Uri uri)
    {
        CurrentServerUrl = uri.AbsoluteUri.TrimEnd('/');
        ErrorMessage = null;
    }

    private void OnOfflineModeChanged(object? sender, bool offline)
    {
        IsOfflineMode = offline;
        ErrorMessage = null;
    }

    private void ResetLocalSessionState()
    {
        Session = null;
        Email = string.Empty;
        Password = string.Empty;
        ErrorMessage = null;
        UserAddress = string.Empty;
        ClearSelectedCoordinates();
        SavedVacanciesCount = 0;
        TotalSearches = 0;
        RecentSearches.Clear();
        TopTechnologies.Clear();
        TopCategories.Clear();
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(HasNoActivity));
        if (_distanceService is not null)
        {
            _distanceService.UserAddress = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        string email = Email.Trim();
        ErrorMessage = Validate(email, Password, IsRegisterMode);
        if (ErrorMessage is not null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            AuthResponse response = IsRegisterMode
                ? await _gateway.RegisterAsync(new RegisterRequest { Email = email, Password = Password, Role = SelectedRole.Role })
                : await _gateway.LoginAsync(new LoginRequest { Email = email, Password = Password });

            Session = AuthSession.FromResponse(response);
            Password = string.Empty;
            await RekeyGuestFavoritesAsync();
            _messenger?.Send(new UserAuthStateChangedMessage(true, response.Email));
            await LoadProfileAddressAsync();
            await LoadPersonalStatsAsync();
        }
        catch (ApiException ex)
        {
            // Для 400 сервер додає причини по полях — показуємо їх, а не лише загальний заголовок.
            ErrorMessage = ex.Error is { Details.Count: > 0 } error
                ? string.Join(Environment.NewLine, error.Details.Select(d => d.Message))
                : ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSubmit() => !IsBusy;

    /// <summary>
    /// Переносить гостьові збереження на авторизованого користувача і штовхає їх на сервер.
    /// Best-effort: провал не блокує вхід (повтор станеться фоновою синхронізацією).
    /// </summary>
    private async Task RekeyGuestFavoritesAsync()
    {
        if (_favoritesSync is null)
        {
            return;
        }

        try
        {
            string ownerKey = await _favoritesSync.ResolveOwnerKeyAsync(CancellationToken.None);
            if (!string.Equals(ownerKey, ClientSavedVacancyDB.GuestOwnerKey, StringComparison.Ordinal))
            {
                await _favoritesSync.RekeyAndSyncGuestAsync(ownerKey, CancellationToken.None);
            }
        }
        catch
        {
            // Офлайн або інший збій — повтор при наступній синхронізації.
        }
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        await _gateway.LogoutAsync();
        Email = string.Empty;
        ResetLocalSessionState();
        _messenger?.Send(new UserAddressChangedMessage(null));
        _messenger?.Send(new UserAuthStateChangedMessage(false, null));
    }

    /// <returns>Повідомлення про першу порушену вимогу або null, якщо все гаразд.</returns>
    public static string? Validate(string email, string password, bool isRegister)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            return "Введіть коректну електронну адресу.";
        }

        if (string.IsNullOrEmpty(password))
        {
            return "Введіть пароль.";
        }

        if (isRegister)
        {
            if (password.Length is < PasswordMinLength or > PasswordMaxLength)
            {
                return $"Пароль має містити від {PasswordMinLength} до {PasswordMaxLength} символів.";
            }

            // char.IsDigit = будь-яка Unicode-цифра, як \d у серверному RegularExpression.
            if (!password.Any(char.IsDigit))
            {
                return "Пароль має містити хоча б одну цифру.";
            }
        }

        return null;
    }
}

/// <summary>
/// Пункт вибору ролі (Picker показує Title).
/// </summary>
public sealed record RoleOption(UserRole Role, string Title)
{
    public override string ToString() => Title;
}
