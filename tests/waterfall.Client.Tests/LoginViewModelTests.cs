// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).
// AI: тести текстів режимів, SessionText, RoleOption, відсутнього токена і блокування входу під час запиту (Lab 06); перевірено: dotnet test, звіт покриття.

using System.Net;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Time.Testing;
using Waterfall.Client.Entities;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Client.Services;
using Waterfall.Client.ViewModels;

namespace Waterfall.Client.Tests;

public class LoginViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions CaseInsensitiveJson = new() { PropertyNameCaseInsensitive = true };

    private readonly FakeGateway _gateway = new();
    private readonly InMemoryTokenStore _tokens = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly LoginViewModel _vm;

    public LoginViewModelTests()
    {
        _vm = new LoginViewModel(_gateway, _tokens, _time);
    }

    /// <summary>
    /// JWT у форматі сервера (#67): лише payload має значення, підпис клієнт не перевіряє.
    /// </summary>
    private static string Jwt(string payloadJson)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("""{"alg":"HS256","typ":"JWT"}""")}.{B64(payloadJson)}.sig";
    }

    private static long Unix(DateTimeOffset t) => t.ToUnixTimeSeconds();

    [Theory]
    [InlineData("", "pw", false, "Введіть коректну електронну адресу.")]
    [InlineData("no-at-sign", "pw", false, "Введіть коректну електронну адресу.")]
    [InlineData("a@b.c", "", false, "Введіть пароль.")]
    [InlineData("a@b.c", "x", false, null)]
    [InlineData("a@b.c", "short1", true, "Пароль має містити від 12 до 32 символів.")]
    [InlineData("a@b.c", "abcdefghijk1abcdefghijk1abcdefghi", true, "Пароль має містити від 12 до 32 символів.")]
    [InlineData("a@b.c", "abcdefghijkl", true, "Пароль має містити хоча б одну цифру.")]
    [InlineData("a@b.c", "abcdefghijk1", true, null)]
    [InlineData("a@b.c", "abcdefghijk1abcdefghijk1abcdefgh", true, null)]
    public void Validate_RegisterEnforcesServerPolicy_LoginDoesNot(string email, string password, bool register, string? expected)
    {
        Assert.Equal(expected, LoginViewModel.Validate(email, password, register));
    }

    [Fact]
    public async Task InvalidInput_DoesNotCallServer()
    {
        _vm.IsRegisterMode = true;
        _vm.Email = "a@b.c";
        _vm.Password = "tooshort";

        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(_gateway.AuthRequests);
        Assert.True(_vm.HasError);
        Assert.False(_vm.IsLoggedIn);
    }

    [Theory]
    [InlineData(false, "Вхід", "Увійти", "Немає облікового запису? Зареєструватися", null, "")]
    [InlineData(true, "Реєстрація", "Зареєструватися", "Вже маєте обліковий запис? Увійти", "Від 12 до 32 символів, хоча б одна цифра", "")]
    public void ModeSwitch_UpdatesAllTexts(bool register, string form, string submit, string switchBack,
        string? hint, string sessionText)
    {
        _vm.IsRegisterMode = register;

        Assert.Equal((form, submit), (_vm.FormTitle, _vm.SubmitText));
        Assert.Contains(switchBack, _vm.SwitchModeText);
        Assert.Equal(hint, _vm.PasswordHint);
        Assert.Equal(sessionText, _vm.SessionText);
        Assert.Equal(sessionText, _vm.UserEmail);
        Assert.Equal(sessionText, _vm.UserRoleText);
    }

    [Fact]
    public void RoleOption_ToStringShowsTitle()
    {
        Assert.Equal("Шукач роботи", _vm.Roles[0].ToString());
    }

    [Fact]
    public async Task SessionText_ShowsLocalExpiryTime()
    {
        _gateway.Auth = () => new AuthResponse { Token = "t", Email = "kosta@ukma.edu.ua", Role = UserRole.JobSeeker, ExpiresAt = Now.AddHours(1) };
        _vm.Email = "kosta@ukma.edu.ua";
        _vm.Password = "anything";
        await _vm.SubmitCommand.ExecuteAsync(null);

        string expected = _vm.Session!.ExpiresAt.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.GetCultureInfo("uk-UA"));

        Assert.Equal($"Сесія дійсна до {expected}", _vm.SessionText);
    }

    [Fact]
    public async Task SwitchMode_ClearsError()
    {
        _vm.IsRegisterMode = true;
        _vm.Email = "a@b.c";
        _vm.Password = "tooshort";
        await _vm.SubmitCommand.ExecuteAsync(null);
        Assert.True(_vm.HasError);

        _vm.SwitchModeCommand.Execute(null);

        Assert.False(_vm.HasError);
        Assert.False(_vm.IsRegisterMode);
    }

    [Fact]
    public async Task Register_SendsTrimmedEmailAndChosenRole_ThenShowsSession()
    {
        _gateway.Auth = () => new AuthResponse { Token = "t", Email = "kosta@ukma.edu.ua", Role = UserRole.Analyst, ExpiresAt = Now.AddMinutes(15) };
        _vm.SwitchModeCommand.Execute(null);
        _vm.Email = "  kosta@ukma.edu.ua ";
        _vm.Password = "correcthorse1";
        _vm.SelectedRole = _vm.Roles.Single(r => r.Role == UserRole.Analyst);

        await _vm.SubmitCommand.ExecuteAsync(null);

        RegisterRequest sent = Assert.IsType<RegisterRequest>(Assert.Single(_gateway.AuthRequests));
        Assert.Equal(("kosta@ukma.edu.ua", UserRole.Analyst), (sent.Email, sent.Role));
        Assert.True(_vm.IsLoggedIn);
        Assert.Equal("kosta@ukma.edu.ua", _vm.UserEmail);
        Assert.Equal("Аналітик ринку", _vm.UserRoleText);
        Assert.Equal(string.Empty, _vm.Password);
        Assert.False(_vm.IsBusy);
    }

    [Fact]
    public async Task LoginMode_SendsLoginRequest()
    {
        _gateway.Auth = () => new AuthResponse { Token = "t", Email = "a@b.c", ExpiresAt = Now.AddMinutes(15) };
        _vm.Email = "a@b.c";
        _vm.Password = "anything";

        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.IsType<LoginRequest>(Assert.Single(_gateway.AuthRequests));
        Assert.Equal("Шукач роботи", _vm.UserRoleText);
    }

    [Fact]
    public async Task ServerRejection_ShowsMessage_KeepsPasswordForCorrection()
    {
        _gateway.Auth = () => throw new ApiException(HttpStatusCode.Unauthorized, null, "Невірний email або пароль.");
        _vm.Email = "a@b.c";
        _vm.Password = "wrong";

        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("Невірний email або пароль.", _vm.ErrorMessage);
        Assert.False(_vm.IsLoggedIn);
        Assert.Equal("wrong", _vm.Password);
    }

    [Fact]
    public async Task ValidationErrorWithDetails_ShowsFieldMessages()
    {
        ApiError error = new()
        {
            Code = "VALIDATION_ERROR",
            Message = "Невалідні дані запиту реєстрації.",
            Details = [new ApiValidationError { Field = "email", Message = "Поле email повинно бути валідною електронною адресою" }]
        };
        _gateway.Auth = () => throw new ApiException(HttpStatusCode.BadRequest, error, error.Message);
        _vm.IsRegisterMode = true;
        _vm.Email = "a@b";
        _vm.Password = "correcthorse1";

        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("Поле email повинно бути валідною електронною адресою", _vm.ErrorMessage);
    }

    [Fact]
    public async Task Logout_ClearsSessionThroughGateway()
    {
        _gateway.Auth = () => new AuthResponse { Token = "t", Email = "a@b.c", ExpiresAt = Now.AddMinutes(15) };
        _vm.Email = "a@b.c";
        _vm.Password = "pw";
        await _vm.SubmitCommand.ExecuteAsync(null);

        await _vm.LogoutCommand.ExecuteAsync(null);

        Assert.Equal(1, _gateway.LogoutCalls);
        Assert.True(_vm.IsLoggedOut);
        Assert.Equal(string.Empty, _vm.Email);
        Assert.Equal(string.Empty, _vm.Password);
    }

    [Fact]
    public async Task Restore_ValidToken_ShowsUserFromClaims()
    {
        _tokens.Token = Jwt($$"""{"sub":"u1","email":"kosta@ukma.edu.ua","role":"Analyst","exp":{{Unix(Now.AddMinutes(10))}}}""");

        await _vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(_vm.IsLoggedIn);
        Assert.Equal("kosta@ukma.edu.ua", _vm.UserEmail);
        Assert.Equal(UserRole.Analyst, _vm.Session!.Role);
        Assert.NotNull(_tokens.Token);
    }

    [Fact]
    public async Task Restore_LongFormRoleClaim_IsRecognized()
    {
        _tokens.Token = Jwt($$"""{"email":"a@b.c","http://schemas.microsoft.com/ws/2008/06/identity/claims/role":"Analyst","exp":{{Unix(Now.AddMinutes(10))}}}""");

        await _vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.Equal(UserRole.Analyst, _vm.Session?.Role);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Restore_ExpiredToken_LogsOutAndClearsStorage(int minutesFromNow)
    {
        _tokens.Token = Jwt($$"""{"email":"a@b.c","role":"JobSeeker","exp":{{Unix(Now.AddMinutes(minutesFromNow))}}}""");

        await _vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(_vm.IsLoggedOut);
        Assert.Null(_tokens.Token);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("a.%%%.c")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ1MSJ9.sig")]
    public async Task Restore_UnreadableToken_LogsOutAndClearsStorage(string token)
    {
        _tokens.Token = token;

        await _vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(_vm.IsLoggedOut);
        Assert.Null(_tokens.Token);
    }

    [Fact]
    public async Task Restore_WithoutStoredToken_StaysLoggedOutWithoutClearing()
    {
        // Жодного токена не збережено: сесії немає, а ClearAsync не викликається (чистити нічого).
        _tokens.Token = null;

        await _vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(_vm.IsLoggedOut);
        Assert.Equal(0, _tokens.ClearCalls);
    }

    [Fact]
    public async Task Restore_ExpiredAccessWithValidRefresh_RestoresSession()
    {
        InMemoryTokenStore tokens = new()
        {
            Token = Jwt($$"""{"sub":"u1","email":"kosta@ukma.edu.ua","role":"JobSeeker","exp":{{Unix(Now.AddMinutes(-5))}}}"""),
            RefreshToken = "rt-1"
        };
        FakeGateway gateway = new() { TokenStore = tokens };
        string freshJwt = Jwt($$"""{"sub":"u1","email":"kosta@ukma.edu.ua","role":"JobSeeker","exp":{{Unix(Now.AddMinutes(10))}}}""");
        gateway.RefreshFunc = _ => new AuthResponse
        {
            Token = freshJwt,
            ExpiresAt = Now.AddMinutes(10),
            UserId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Email = "kosta@ukma.edu.ua",
            Role = UserRole.JobSeeker,
            RefreshToken = "rt-2",
            RefreshExpiresAt = Now.AddDays(14)
        };
        LoginViewModel vm = new(gateway, tokens, _time);

        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedIn);
        Assert.Equal("rt-2", tokens.RefreshToken);
        Assert.Equal(1, gateway.RefreshCalls);
    }

    [Fact]
    public async Task Restore_ExpiredAccessWithFailingRefresh_LogsOut()
    {
        InMemoryTokenStore tokens = new()
        {
            Token = Jwt($$"""{"email":"a@b.c","role":"JobSeeker","exp":{{Unix(Now.AddMinutes(-5))}}}"""),
            RefreshToken = "bad-rt"
        };
        FakeGateway gateway = new();
        gateway.RefreshFunc = _ => throw new ApiException(System.Net.HttpStatusCode.Unauthorized, null, "bad");
        LoginViewModel vm = new(gateway, tokens, _time);

        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedOut);
        Assert.Null(tokens.Token);
        Assert.Equal(1, gateway.RefreshCalls);
    }

    [Fact]
    public async Task Submit_WhileRequestPending_DisablesSubmit()
    {
        // Поки сервер не відповів: кнопка недоступна (інакше користувач надіслав би дублікат запиту).
        _gateway.DeferredAuth = new TaskCompletionSource<AuthResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        _vm.Email = "a@b.c";
        _vm.Password = "anything";

        Task submit = _vm.SubmitCommand.ExecuteAsync(null);
        Assert.False(_vm.SubmitCommand.CanExecute(null));

        _gateway.DeferredAuth.SetResult(new AuthResponse { Token = "t", Email = "a@b.c", ExpiresAt = Now.AddMinutes(15) });
        await submit;

        Assert.True(_vm.IsLoggedIn);
        Assert.True(_vm.SubmitCommand.CanExecute(null));
        Assert.False(_vm.IsBusy);
    }

    [Fact]
    public void SaveAddress_UpdatesDistanceServiceAndBroadcastsMessenger()
    {
        CommunityToolkit.Mvvm.Messaging.StrongReferenceMessenger messenger = new();
        UserAddressChangedMessage? received = null;
        CommunityToolkit.Mvvm.Messaging.IMessengerExtensions.Register<UserAddressChangedMessage>(messenger, this, (_, msg) => received = msg);

        Waterfall.Client.Services.GeoDistanceService distanceService = new();
        LoginViewModel vm = new(_gateway, _tokens, _time, distanceService, messenger);

        Assert.Equal(string.Empty, vm.UserAddress);

        vm.UserAddress = "вул. Володимирська, 10, Київ";
        vm.SaveAddressCommand.Execute(null);

        Assert.Equal("вул. Володимирська, 10, Київ", distanceService.UserAddress);
        Assert.NotNull(received);
        Assert.Equal("вул. Володимирська, 10, Київ", received.Address);
        Assert.Equal("Адресу збережено! Відстань до вакансій оновлено.", vm.StatusMessage);
    }

    [Fact]
    public async Task Logout_ClearsUserAddressAndResetsDistanceService()
    {
        CommunityToolkit.Mvvm.Messaging.StrongReferenceMessenger messenger = new();
        UserAddressChangedMessage? received = null;
        CommunityToolkit.Mvvm.Messaging.IMessengerExtensions.Register<UserAddressChangedMessage>(messenger, this, (_, msg) => received = msg);

        Waterfall.Client.Services.GeoDistanceService distanceService = new() { UserAddress = "вул. Хрещатик, 22, Київ" };
        LoginViewModel vm = new(_gateway, _tokens, _time, distanceService, messenger);

        _gateway.Auth = () => new AuthResponse { Token = Jwt("""{"sub":"66666666-6666-6666-6666-66666666666a","email":"a@b.c","role":"JobSeeker"}"""), Email = "a@b.c", ExpiresAt = Now.AddHours(1) };
        vm.Email = "a@b.c";
        vm.Password = "anypassword";
        await vm.SubmitCommand.ExecuteAsync(null);

        vm.UserAddress = "вул. Володимирська, 10, Київ";
        vm.SaveAddressCommand.Execute(null);

        await vm.LogoutCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, vm.UserAddress);
        Assert.Null(distanceService.UserAddress);
        Assert.NotNull(received);
        Assert.Null(received.Address);
    }

    [Fact]
    public async Task SaveAddress_WhenLoggedIn_PersistsAddressToServerDatabase()
    {
        Waterfall.Client.Services.GeoDistanceService distanceService = new();
        LoginViewModel vm = new(_gateway, _tokens, _time, distanceService);

        _gateway.Auth = () => new AuthResponse { Token = Jwt("""{"sub":"66666666-6666-6666-6666-66666666666a","email":"a@b.c","role":"JobSeeker"}"""), Email = "a@b.c", ExpiresAt = Now.AddHours(1) };
        vm.Email = "a@b.c";
        vm.Password = "anypassword";
        await vm.SubmitCommand.ExecuteAsync(null);

        vm.UserAddress = "Київ, вул. Польова, 15";
        await vm.SaveAddressCommand.ExecuteAsync(null);

        Assert.Contains("Київ, вул. Польова, 15", _gateway.SavedProfileAddresses);
    }

    [Fact]
    public void SelectAddressSuggestion_UpdatesAddressAndClearsSuggestions()
    {
        LoginViewModel vm = new(_gateway, _tokens, _time);
        vm.AddressSuggestions.Add("Київ, вул. Мечникова, 2");
        vm.AddressSuggestions.Add("Київ, Спортивна площа, 1а");
        Assert.True(vm.HasSuggestions);

        vm.SelectAddressSuggestionCommand.Execute("Київ, Спортивна площа, 1а");

        Assert.Equal("Київ, Спортивна площа, 1а", vm.UserAddress);
        Assert.False(vm.HasSuggestions);
        Assert.Empty(vm.AddressSuggestions);
    }

    [Fact]
    public void CloseSuggestions_ClearsSuggestionsList()
    {
        LoginViewModel vm = new(_gateway, _tokens, _time);
        vm.AddressSuggestions.Add("Київ, вул. Мечникова, 2");
        Assert.True(vm.HasSuggestions);

        vm.CloseSuggestionsCommand.Execute(null);

        Assert.False(vm.HasSuggestions);
        Assert.Empty(vm.AddressSuggestions);
    }

    [Fact]
    public async Task UpdateMapForAddressAsync_ResolvesCoordinates_AndSetsMapHtml()
    {
        _gateway.CoordinatesHandler = addr => new Waterfall.Client.Models.Geo.CoordinatesDto
        {
            Latitude = 50.4378,
            Longitude = 30.5220
        };

        LoginViewModel vm = new(_gateway, _tokens, _time);
        await vm.UpdateMapForAddressAsync("Київ, Спортивна площа, 1а");

        Assert.True(vm.HasSelectedCoordinates);
        Assert.Equal(50.4378, vm.SelectedLatitude);
        Assert.Equal(30.5220, vm.SelectedLongitude);
        Assert.Equal("50.4378, 30.5220", vm.CoordinatesDisplay);
        Assert.Contains("50.437800", vm.MapHtml);
        Assert.Contains("30.522000", vm.MapHtml);
        Assert.Contains("leaflet", vm.MapHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateMapForAddressAsync_ClearsMap_WhenAddressIsEmpty()
    {
        LoginViewModel vm = new(_gateway, _tokens, _time);
        vm.SetSelectedCoordinates(50.4501, 30.5234, "Київ, Хрещатик");
        Assert.True(vm.HasSelectedCoordinates);

        await vm.UpdateMapForAddressAsync("");

        Assert.False(vm.HasSelectedCoordinates);
        Assert.Null(vm.SelectedLatitude);
        Assert.Null(vm.SelectedLongitude);
        Assert.Empty(vm.MapHtml);
        Assert.Empty(vm.CoordinatesDisplay);
    }

    [Fact]
    public void MapHtmlHelper_GeneratesExpectedLeafletAndFallbackTags()
    {
        string html = Waterfall.Client.Helpers.MapHtmlHelper.GenerateMapHtml(50.4501, 30.5234, "Київ, вул. Хрещатик, 22");

        Assert.Contains("50.450100", html);
        Assert.Contains("30.523400", html);
        Assert.Contains("custom-pin", html);
        Assert.Contains("custom-pulse", html);
        Assert.Contains("openstreetmap.org", html);
        Assert.Contains("Хрещатик", html);
    }

    [Fact]
    public async Task RestoreSession_LoadsPersonalStats_WhenJobSeeker_Test28()
    {
        _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
        {
            SavedVacanciesCount = 3,
            TotalSearches = 5,
            TopTechnologies = [new() { Name = "Python", Count = 10 }, new() { Name = "Java", Count = 2 }],
            TopCategories = [new() { Name = "Backend", Count = 12 }],
            RecentSearches = ["Python junior", ".NET remote", "React", "Docker", "QA"]
        };

        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");

        LoginViewModel vm = new(_gateway, _tokens, _time);
        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedIn);
        Assert.Equal(3, vm.SavedVacanciesCount);
        Assert.Equal(5, vm.TotalSearches);
        Assert.Equal(2, vm.TopTechnologies.Count);
        Assert.Equal("Python (10)", vm.TopTechnologies[0]);
        Assert.Equal(5, vm.RecentSearches.Count);
        Assert.Equal("Python junior", vm.RecentSearches[0]);
        Assert.True(vm.HasActivity);
        Assert.False(vm.HasNoActivity);
    }

    [Fact]
    public async Task VacancySaveChanged_UpdatesSavedCountAndReloadsStats_Test29()
    {
        CommunityToolkit.Mvvm.Messaging.IMessenger messenger = new CommunityToolkit.Mvvm.Messaging.StrongReferenceMessenger();
        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");

        _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
        {
            SavedVacanciesCount = 3,
            TotalSearches = 5,
            TopTechnologies = [new() { Name = "Python", Count = 10 }]
        };

        LoginViewModel vm = new(_gateway, _tokens, _time, messenger: messenger);
        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.SavedVacanciesCount);

        // Коли користувач зберігає нову вакансію
        _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
        {
            SavedVacanciesCount = 4,
            TotalSearches = 5,
            TopTechnologies = [new() { Name = "Python", Count = 11 }]
        };

        messenger.Send(new VacancySaveChangedMessage(Guid.NewGuid(), true));

        // Даємо завершитися асинхронному обробнику повідомлення
        await Task.Delay(50);

        Assert.Equal(4, vm.SavedVacanciesCount);
        Assert.Equal("Python (11)", vm.TopTechnologies[0]);
    }

    [Fact]
    public async Task LoadPersonalStats_EmptyActivity_ShowsEmptyState_Test30()
    {
        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");

        _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
        {
            SavedVacanciesCount = 0,
            TotalSearches = 0,
            TopTechnologies = [],
            TopCategories = [],
            RecentSearches = []
        };

        LoginViewModel vm = new(_gateway, _tokens, _time);
        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedIn);
        Assert.Equal(0, vm.SavedVacanciesCount);
        Assert.Equal(0, vm.TotalSearches);
        Assert.Empty(vm.TopTechnologies);
        Assert.Empty(vm.RecentSearches);
        Assert.False(vm.HasActivity);
        Assert.True(vm.HasNoActivity);
    }

    [Fact]
    public async Task ClearRecentSearches_CallsGatewayAndClearsList()
    {
        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");

        _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
        {
            SavedVacanciesCount = 0,
            TotalSearches = 2,
            RecentSearches = ["Python", ".NET"]
        };

        LoginViewModel vm = new(_gateway, _tokens, _time);
        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.NotEmpty(vm.RecentSearches);

        await vm.ClearRecentSearchesCommand.ExecuteAsync(null);

        Assert.Equal(1, _gateway.ClearSearchHistoryCalls);
        Assert.Empty(vm.RecentSearches);
        Assert.Equal(0, vm.TotalSearches);
        Assert.True(vm.HasNoActivity);
        Assert.Equal("Історію пошукових запитів очищено.", vm.StatusMessage);
    }

    [Fact]
    public async Task Login_AsAdmin_ShowsAdminRoleText()
    {
        _gateway.Auth = () => new AuthResponse
        {
            Token = Jwt($$"""{"sub":"u-admin","email":"admin@waterfall.local","role":"Admin","exp":{{Unix(Now.AddMinutes(15))}}}"""),
            Email = "admin@waterfall.local",
            Role = UserRole.Admin,
            ExpiresAt = Now.AddMinutes(15)
        };
        _vm.Email = "admin@waterfall.local";
        _vm.Password = "AdminPass12345";

        await _vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(_vm.IsLoggedIn);
        Assert.Equal("Адміністратор", _vm.UserRoleText);
    }

    [Fact]
    public async Task Restore_ValidAdminToken_ShowsAdminRoleTextAndBroadcastsAuthMessage()
    {
        StrongReferenceMessenger messenger = new();
        List<UserAuthStateChangedMessage> authMessages = [];
        messenger.Register<UserAuthStateChangedMessage>(this, (_, msg) => authMessages.Add(msg));

        _tokens.Token = Jwt($$"""{"sub":"u-admin","email":"admin@waterfall.local","role":"Admin","exp":{{Unix(Now.AddMinutes(10))}}}""");
        LoginViewModel vm = new(_gateway, _tokens, _time, messenger: messenger);

        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedIn);
        Assert.Equal(UserRole.Admin, vm.Session!.Role);
        Assert.Equal("Адміністратор", vm.UserRoleText);
        UserAuthStateChangedMessage sent = Assert.Single(authMessages);
        Assert.True(sent.IsLoggedIn);
        Assert.Equal("admin@waterfall.local", sent.Email);
    }

    [Fact]
    public async Task Restore_CalledTwice_RunsOnlyOnce()
    {
        StrongReferenceMessenger messenger = new();
        int authMessageCount = 0;
        messenger.Register<UserAuthStateChangedMessage>(this, (_, _) => authMessageCount++);

        _tokens.Token = Jwt($$"""{"sub":"u1","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddMinutes(10))}}}""");
        LoginViewModel vm = new(_gateway, _tokens, _time, messenger: messenger);

        await vm.RestoreSessionCommand.ExecuteAsync(null);
        await vm.RestoreSessionCommand.ExecuteAsync(null);

        Assert.Equal(1, authMessageCount);
        Assert.Equal(1, _gateway.PersonalStatsCalls);
    }

    [Fact]
    public async Task ExportAndImportProgress_RoundTripViaFile_CallsGatewayAndRefreshesStats()
    {
        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");
        Guid vacancyId = Guid.NewGuid();
        _gateway.ProgressBackup = new Waterfall.Client.Models.Profile.UserProgressBackupDto
        {
            Version = 1,
            ExportedAt = Now,
            SavedVacancies =
            [
                new Waterfall.Client.Models.Profile.SavedVacancyBackupDto
                {
                    VacancyId = vacancyId,
                    Notes = "Цікава вакансія",
                    SavedAt = Now.AddDays(-1)
                }
            ],
            Searches =
            [
                new Waterfall.Client.Models.Profile.SearchQueryBackupDto
                {
                    QueryText = "C# .NET",
                    SearchedAt = Now.AddHours(-2)
                }
            ],
            Views =
            [
                new Waterfall.Client.Models.Profile.VacancyViewBackupDto
                {
                    VacancyId = vacancyId,
                    ViewedAt = Now.AddHours(-1)
                }
            ]
        };
        _gateway.ImportResult = new Waterfall.Client.Models.Profile.ImportProgressResultDto
        {
            SavedImported = 1,
            SearchesImported = 1,
            ViewsImported = 1,
            TotalImported = 3
        };

        StrongReferenceMessenger messenger = new();
        List<UserProgressImportedMessage> progressMessages = [];
        messenger.Register<UserProgressImportedMessage>(this, (_, msg) => progressMessages.Add(msg));
        LoginViewModel vm = new(_gateway, _tokens, _time, messenger: messenger);
        await vm.RestoreSessionCommand.ExecuteAsync(null);
        int statsCallsBeforeImport = _gateway.PersonalStatsCalls;

        string tempPath = Path.Combine(Path.GetTempPath(), $"waterfall-progress-{Guid.NewGuid():N}.json");
        try
        {
            await vm.ExportProgressToAsync(tempPath);

            Assert.Equal(1, _gateway.ExportProgressCalls);
            Assert.True(File.Exists(tempPath));
            Assert.Contains(tempPath, vm.StatusMessage);

            _gateway.PersonalStats = new Waterfall.Client.Models.Profile.UserStatsDto
            {
                SavedVacanciesCount = 1,
                TotalSearches = 1,
                RecentSearches = ["C# .NET"]
            };

            await vm.ImportProgressFromAsync(tempPath);

            Assert.Equal(1, _gateway.ImportProgressCalls);
            Assert.NotNull(_gateway.ImportedBackup);
            Assert.Single(_gateway.ImportedBackup!.SavedVacancies);
            Assert.Equal("Цікава вакансія", _gateway.ImportedBackup.SavedVacancies[0].Notes);
            Assert.Equal(statsCallsBeforeImport + 1, _gateway.PersonalStatsCalls);
            Assert.Equal(1, vm.SavedVacanciesCount);
            Assert.Contains("збережених 1, пошуків 1, переглядів 1", vm.StatusMessage);
            UserProgressImportedMessage importMessage = Assert.Single(progressMessages);
            Assert.Equal((1, 1, 1), (importMessage.SavedImported, importMessage.SearchesImported, importMessage.ViewsImported));
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public async Task ImportProgressFromAsync_WhenLoggedOutOrBadJson_ShowsErrorAndSkipsGateway()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"waterfall-bad-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempPath, "{ not valid json");

            await _vm.ImportProgressFromAsync(tempPath);
            Assert.Equal(0, _gateway.ImportProgressCalls);
            Assert.Contains("увійдіть", _vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

            _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");
            LoginViewModel loggedInVm = new(_gateway, _tokens, _time);
            await loggedInVm.RestoreSessionCommand.ExecuteAsync(null);

            await loggedInVm.ImportProgressFromAsync(tempPath);
            Assert.Equal(0, _gateway.ImportProgressCalls);
            Assert.Contains("пошкоджений JSON", loggedInVm.StatusMessage);

            await File.WriteAllTextAsync(tempPath, """{"version":99}""");
            await loggedInVm.ImportProgressFromAsync(tempPath);
            Assert.Equal(0, _gateway.ImportProgressCalls);
            Assert.Contains("невідомий формат або версію", loggedInVm.StatusMessage);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public async Task ImportProgress_NothingImported_DoesNotNotifyOtherTabs()
    {
        _tokens.Token = Jwt($$"""{"sub":"66666666-6666-6666-6666-66666666666a","email":"seeker@example.com","role":"JobSeeker","exp":{{Unix(Now.AddHours(1))}}}""");
        _gateway.ImportResult = new Waterfall.Client.Models.Profile.ImportProgressResultDto { TotalImported = 0 };
        string tempPath = Path.Combine(Path.GetTempPath(), $"waterfall-empty-{Guid.NewGuid():N}.json");

        StrongReferenceMessenger messenger = new();
        List<UserProgressImportedMessage> progressMessages = [];
        messenger.Register<UserProgressImportedMessage>(this, (_, msg) => progressMessages.Add(msg));
        LoginViewModel vm = new(_gateway, _tokens, _time, messenger: messenger);

        try
        {
            await File.WriteAllTextAsync(tempPath, """{"version":1}""");
            await vm.RestoreSessionCommand.ExecuteAsync(null);
            await vm.ImportProgressFromAsync(tempPath);

            Assert.Equal(1, _gateway.ImportProgressCalls);
            Assert.Empty(progressMessages);
            Assert.Contains("не знайдено нових даних", vm.StatusMessage);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private sealed class StubFavoritesSync : ISavedFavoritesSyncService
    {
        public string OwnerKey { get; set; } = "user-1";

        public string? RekeyedTo { get; private set; }

        public bool ThrowOnRekey { get; set; }

        public int SyncCalls { get; private set; }

        public bool IsSyncing => false;

        public Task<string> ResolveOwnerKeyAsync(CancellationToken ct = default) => Task.FromResult(OwnerKey);

        public Task<SavedFavoritesSyncResult> SyncAsync(CancellationToken ct = default)
        {
            SyncCalls++;
            return Task.FromResult(new SavedFavoritesSyncResult(true));
        }

        public Task<SavedFavoritesSyncResult> RekeyAndSyncGuestAsync(string userOwnerKey, CancellationToken ct = default)
        {
            if (ThrowOnRekey)
            {
                return Task.FromException<SavedFavoritesSyncResult>(new HttpRequestException("offline"));
            }

            RekeyedTo = userOwnerKey;
            return Task.FromResult(new SavedFavoritesSyncResult(true));
        }
    }

    private static string NewTempDbPath() => Path.Combine(Path.GetTempPath(), $"wf-login-{Guid.NewGuid():N}.db");

    private static void DeleteTempDb(string dbPath)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task Submit_Login_RekeysGuestFavorites()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            Guid guestId = Guid.NewGuid();
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, guestId, "гостьова");
            StubFavoritesSync sync = new();
            LoginViewModel vm = new(_gateway, _tokens, _time, savedStore: store, favoritesSync: sync);

            _gateway.Auth = () => new AuthResponse { Token = "t", Email = "a@b.c", ExpiresAt = Now.AddMinutes(15) };
            vm.Email = "a@b.c";
            vm.Password = "anything";
            await vm.SubmitCommand.ExecuteAsync(null);

            Assert.True(vm.IsLoggedIn);
            Assert.Equal("user-1", sync.RekeyedTo);
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task Submit_Login_RekeyFails_StillLogsIn()
    {
        StubFavoritesSync sync = new() { ThrowOnRekey = true };
        LoginViewModel vm = new(_gateway, _tokens, _time, favoritesSync: sync);

        _gateway.Auth = () => new AuthResponse { Token = "t", Email = "a@b.c", ExpiresAt = Now.AddMinutes(15) };
        vm.Email = "a@b.c";
        vm.Password = "anything";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoggedIn);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task ExportProgress_GuestOwner_SkipsLocalMerge()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            Guid pendingId = Guid.NewGuid();
            await store.UpsertLocalSaveAsync(ClientSavedVacancyDB.GuestOwnerKey, pendingId, "гостьова");
            StubFavoritesSync sync = new() { OwnerKey = ClientSavedVacancyDB.GuestOwnerKey };
            LoginViewModel vm = new(_gateway, _tokens, _time, savedStore: store, favoritesSync: sync);
            _gateway.ProgressBackup = new UserProgressBackupDto { Version = 1, ExportedAt = Now };

            string tempPath = Path.Combine(Path.GetTempPath(), $"wf-export-{Guid.NewGuid():N}.json");
            try
            {
                await vm.ExportProgressToAsync(tempPath);

                Assert.Equal($"Прогрес експортовано у {tempPath}.", vm.StatusMessage);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }

    [Fact]
    public async Task ExportProgress_MergesLocalPendingFavorites()
    {
        string dbPath = NewTempDbPath();
        try
        {
            EfLocalSavedVacancyStore store = new(dbPath);
            EfLocalVacancyStore vacStore = new(dbPath);
            Guid serverId = Guid.NewGuid();
            Guid pendingId = Guid.NewGuid();
            _gateway.ProgressBackup = new UserProgressBackupDto
            {
                Version = 1,
                ExportedAt = Now,
                SavedVacancies =
                [
                    new SavedVacancyBackupDto { VacancyId = serverId, Notes = "server", SavedAt = Now.AddDays(-1) }
                ]
            };
            await vacStore.SaveVacanciesAsync(
                [new VacancyDto { Id = pendingId, Title = "Pending", Company = "Acme", Category = ".NET", SourceUrl = "https://djinni.co/jobs/9" }],
                isSynced: false);
            await store.UpsertLocalSaveAsync("user-1", pendingId, "локальна");
            StubFavoritesSync sync = new() { OwnerKey = "user-1" };
            LoginViewModel vm = new(_gateway, _tokens, _time, savedStore: store, favoritesSync: sync);

            string tempPath = Path.Combine(Path.GetTempPath(), $"wf-export-{Guid.NewGuid():N}.json");
            try
            {
                await vm.ExportProgressToAsync(tempPath);

                string json = await File.ReadAllTextAsync(tempPath);
                UserProgressBackupDto? backup = JsonSerializer.Deserialize<UserProgressBackupDto>(
                    json, CaseInsensitiveJson);
                Assert.NotNull(backup);
                Assert.Equal(2, backup.SavedVacancies.Count);
                SavedVacancyBackupDto pending = Assert.Single(backup.SavedVacancies, s => s.VacancyId == pendingId);
                Assert.Equal("локальна", pending.Notes);
                Assert.Contains(backup.SavedVacancies, s => s.VacancyId == serverId);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }
        finally
        {
            DeleteTempDb(dbPath);
        }
    }
}

