using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using waterfall.UI.Resources;
using waterfall.UI.Services;
using Waterfall.Client.ViewModels;

namespace waterfall.UI.Controls;

public partial class VacancyCard : ContentView
{
    private readonly record struct CardPalette(
        Color BgSurface,
        Color BgRail,
        Color CardBorder,
        Color TonalSurface,
        Color Divider,
        Color TextPrimary,
        Color TextSecondary,
        Color TextMuted,
        Color Primary,
        Color PrimarySurface,
        Color Danger,
        Color DangerSurface)
    {
        private static readonly CardPalette Default = new(
            BgSurface: Color.FromArgb("#22201E"),
            BgRail: Color.FromArgb("#141312"),
            CardBorder: Color.FromArgb("#2D2A26"),
            TonalSurface: Color.FromArgb("#2C2926"),
            Divider: Color.FromArgb("#2E2B27"),
            TextPrimary: Color.FromArgb("#F2EFEA"),
            TextSecondary: Color.FromArgb("#ABA49A"),
            TextMuted: Color.FromArgb("#767068"),
            Primary: Color.FromArgb("#D4745E"),
            PrimarySurface: Color.FromArgb("#32221E"),
            Danger: Color.FromArgb("#E06C6C"),
            DangerSurface: Color.FromArgb("#331D1D"));

        /// <summary>
        /// Чи збігається завантажена палітра з дефолтною темною, уже зашитою у VacancyCard.xaml.
        /// </summary>
        public bool IsDefault =>
            IsSameColor(BgSurface, Default.BgSurface)
            && IsSameColor(BgRail, Default.BgRail)
            && IsSameColor(CardBorder, Default.CardBorder)
            && IsSameColor(TonalSurface, Default.TonalSurface)
            && IsSameColor(Divider, Default.Divider)
            && IsSameColor(TextPrimary, Default.TextPrimary)
            && IsSameColor(TextSecondary, Default.TextSecondary)
            && IsSameColor(TextMuted, Default.TextMuted)
            && IsSameColor(Primary, Default.Primary)
            && IsSameColor(PrimarySurface, Default.PrimarySurface)
            && IsSameColor(Danger, Default.Danger)
            && IsSameColor(DangerSurface, Default.DangerSurface);

        private static bool IsSameColor(Color left, Color right) =>
            left.Red == right.Red
            && left.Green == right.Green
            && left.Blue == right.Blue
            && left.Alpha == right.Alpha;

        public static CardPalette Load()
        {
            ResourceDictionary? res = Application.Current?.Resources;
            return new CardPalette(
                BgSurface: GetColor(res, "DarkBg1", "#22201E"),
                BgRail: GetColor(res, "DarkRail", "#141312"),
                CardBorder: GetColor(res, "CardBorder", "#2D2A26"),
                TonalSurface: GetColor(res, "TonalSurface", "#2C2926"),
                Divider: GetColor(res, "DividerColor", "#2E2B27"),
                TextPrimary: GetColor(res, "White", "#F2EFEA"),
                TextSecondary: GetColor(res, "TextSecondary", "#ABA49A"),
                TextMuted: GetColor(res, "TextMuted", "#767068"),
                Primary: GetColor(res, "Primary", "#D4745E"),
                PrimarySurface: GetColor(res, "PrimarySurface", "#32221E"),
                Danger: GetColor(res, "Danger", "#E06C6C"),
                DangerSurface: GetColor(res, "DangerSurface", "#331D1D"));
        }

        private static Color GetColor(ResourceDictionary? res, string key, string fallbackHex) =>
            res is not null && res.TryGetValue(key, out object? value) && value is Color color
                ? color
                : Color.FromArgb(fallbackHex);
    }

    /// <summary>
    /// Empty static styles assigned to VacancyCard child controls so MAUI skips global
    /// implicit Border/Label/BoxView styles (which attach ~40 DynamicResource subscriptions per card).
    /// </summary>
    public static readonly Style RawBorderStyle = new(typeof(Border));
    public static readonly Style RawLabelStyle = new(typeof(Label));
    public static readonly Style RawBoxViewStyle = new(typeof(BoxView));

    private const int LiveCardsPruneThreshold = 96;
    private const string ViewedTransitionAnimName = "ViewedTransition";
    private const string DismissCollapseAnimName = "DismissCollapse";
    private static readonly List<WeakReference<VacancyCard>> LiveCards = [];
    private static CardPalette s_palette = CardPalette.Load();
    private static bool s_paletteIsDefault;
    private static SolidColorBrush s_heartPrimaryBrush = new(Color.FromArgb("#D4745E"));
    private static SolidColorBrush s_heartMutedBrush = new(Color.FromArgb("#767068"));
    private static SolidColorBrush s_cardBorderBrush = new(Color.FromArgb("#2D2A26"));

    static VacancyCard()
    {
        s_paletteIsDefault = s_palette.IsDefault;
        if (!s_paletteIsDefault)
        {
            CreatePaletteBrushes();
        }

        ThemeService.PaletteChanged += OnGlobalPaletteChanged;
    }

    private readonly TapGestureRecognizer _sourceTapRecognizer;
    private VacancyItemViewModel? _currentViewModel;
    private WebView? _mapWebView;
    private bool _hasActiveAnimation;
    private bool? _boundIsActive;
    private bool? _boundHasSalary;
    private bool? _boundCanSave;
    private bool? _boundIsSaved;
    private bool? _boundCanMarkViewed;
    private bool? _boundIsViewed;
    private bool? _boundSelectionMode;
    private bool? _boundIsSelected;
    private bool? _boundIsSelectionLocked;
    private bool? _boundHasSourceUrl;
    private bool? _boundIsDetailsExpanded;
    private double _boundMaxChipWidth;

    public VacancyCard()
    {
        InitializeComponent();

        _sourceTapRecognizer = new TapGestureRecognizer();
        _sourceTapRecognizer.Tapped += OnOpenSourceTapped;

        RegisterLiveCard(this);
        if (!s_paletteIsDefault)
        {
            ApplyThemeColors();
        }

        BindingContextChanged += OnBindingContextChanged;
    }

    private static void CreatePaletteBrushes()
    {
        s_heartPrimaryBrush = new SolidColorBrush(s_palette.Primary);
        s_heartMutedBrush = new SolidColorBrush(s_palette.TextMuted);
        s_cardBorderBrush = new SolidColorBrush(s_palette.CardBorder);
    }

    private static void RegisterLiveCard(VacancyCard card)
    {
        if (LiveCards.Count > LiveCardsPruneThreshold)
        {
            PruneDeadCards();
        }

        LiveCards.Add(new WeakReference<VacancyCard>(card));
    }

    private static void PruneDeadCards()
    {
        for (int i = LiveCards.Count - 1; i >= 0; i--)
        {
            if (!LiveCards[i].TryGetTarget(out _))
            {
                LiveCards.RemoveAt(i);
            }
        }
    }

    private static void OnGlobalPaletteChanged(object? sender, EventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(RefreshAllLiveCards);
            return;
        }

        RefreshAllLiveCards();
    }

    private static void RefreshAllLiveCards()
    {
        s_palette = CardPalette.Load();
        s_paletteIsDefault = s_palette.IsDefault;
        CreatePaletteBrushes();
        for (int i = LiveCards.Count - 1; i >= 0; i--)
        {
            if (LiveCards[i].TryGetTarget(out VacancyCard? card))
            {
                card.ApplyThemeColors();
            }
            else
            {
                LiveCards.RemoveAt(i);
            }
        }
    }

    private void InvalidateCachedVisualState()
    {
        _boundIsActive = null;
        _boundHasSalary = null;
        _boundCanSave = null;
        _boundIsSaved = null;
        _boundCanMarkViewed = null;
        _boundIsViewed = null;
        _boundSelectionMode = null;
        _boundIsSelected = null;
        _boundIsSelectionLocked = null;
        _boundHasSourceUrl = null;
        _boundIsDetailsExpanded = null;
        _boundMaxChipWidth = 0;
    }

    private static void SetVisible(View view, bool visible)
    {
        if (view.IsVisible != visible)
        {
            view.IsVisible = visible;
        }
    }

    private static void SetText(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal))
        {
            label.Text = text;
        }
    }

    private void ApplyThemeColors()
    {
        InvalidateCachedVisualState();
        CardPalette p = s_palette;
        CardBorder.BackgroundColor = p.BgSurface;
        CardBorder.Stroke = s_cardBorderBrush;

        TitleLabel.TextColor = p.TextPrimary;
        CompanyLabel.TextColor = p.TextSecondary;
        DatesLabel.TextColor = p.TextMuted;
        ArchivedBadge.BackgroundColor = p.TonalSurface;
        ArchivedLabel.TextColor = p.TextMuted;
        AddressPinLabel.TextColor = p.TextMuted;
        AddressLabel.TextColor = p.TextSecondary;
        MapToggleLabel.TextColor = p.Primary;
        DescriptionLabel.TextColor = p.TextSecondary;
        NotesLabel.TextColor = p.TextMuted;

        SkillChip0.BackgroundColor = p.TonalSurface;
        SkillLabel0.TextColor = p.TextSecondary;
        SkillChip1.BackgroundColor = p.TonalSurface;
        SkillLabel1.TextColor = p.TextSecondary;
        SkillChip2.BackgroundColor = p.TonalSurface;
        SkillLabel2.TextColor = p.TextSecondary;
        MoreSkillsChip.BackgroundColor = p.TonalSurface;
        MoreSkillsLabel.TextColor = p.TextMuted;

        DividerBox.Color = p.Divider;
        SourceLabel.TextColor = p.TextMuted;
        SourceExternalIcon.TextColor = p.TextMuted;
        AiButtonBorder.BackgroundColor = p.TonalSurface;
        AiSparklesLabel.TextColor = p.Primary;
        AiTextLabel.TextColor = p.TextSecondary;

        if (_currentViewModel is not null)
        {
            ApplySavedState(_currentViewModel, updateNotes: false);
            ApplyViewedState(_currentViewModel);
            ApplySelectionState(_currentViewModel);
            UpdateNotesLabel(_currentViewModel);
            UpdateMetaRow(_currentViewModel);
            UpdateDetailsToggle(_currentViewModel);
            if (_currentViewModel.IsMapExpanded)
            {
                UpdateMapSection();
            }

            if (_currentViewModel.IsDetailsExpanded)
            {
                UpdateDetailsPanel();
            }
        }
        else
        {
            SalaryLabel.TextColor = p.TextPrimary;
            MetaLabel.TextColor = p.TextMuted;
            HeartPath.Fill = Brush.Transparent;
            HeartPath.Stroke = s_heartMutedBrush;
            ViewedBorder.BackgroundColor = Colors.Transparent;
            ViewedIconLabel.Text = Icons.Eye;
            ViewedIconLabel.TextColor = p.TextMuted;
            DetailsChevronLabel.TextColor = p.TextMuted;
            SelectBorder.IsVisible = false;
            SelectBorder.Stroke = s_heartMutedBrush;
            SelectBorder.BackgroundColor = Colors.Transparent;
            SelectBorder.Opacity = 1.0;
            SelectIconLabel.IsVisible = false;
            AiTextLabel.Text = "ШІ-аналіз";
        }
    }

    private void OnBindingContextChanged(object? sender, EventArgs e)
    {
        VacancyItemViewModel? next = BindingContext as VacancyItemViewModel;
        if (ReferenceEquals(_currentViewModel, next))
        {
            return;
        }

        if (_currentViewModel is not null)
        {
            _currentViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _currentViewModel.SelectionLimitReached -= OnSelectionLimitReached;
        }

        _currentViewModel = next;

        if (_currentViewModel is not null)
        {
            _currentViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _currentViewModel.SelectionLimitReached += OnSelectionLimitReached;
            BindToViewModel(_currentViewModel);
            _ = _currentViewModel.EnsureDistanceLoadedAsync();
        }
        else
        {
            ResetUnboundState();
        }
    }

    private void BindToViewModel(VacancyItemViewModel vm)
    {
        if (_hasActiveAnimation)
        {
            this.AbortAnimation(ViewedTransitionAnimName);
            this.AbortAnimation(DismissCollapseAnimName);
            CardBorder.CancelAnimations();
            _hasActiveAnimation = false;
            _boundIsActive = null;
            _boundIsViewed = null;
        }

        if (HeightRequest != -1)
        {
            HeightRequest = -1;
        }

        if (!CardBorder.IsVisible)
        {
            CardBorder.IsVisible = true;
        }

        if (CardBorder.TranslationX != 0)
        {
            CardBorder.TranslationX = 0;
        }

        if (HeartPath.Scale != 1.0)
        {
            HeartPath.CancelAnimations();
            HeartPath.Scale = 1.0;
        }

        SetText(TitleLabel, vm.Title);
        SetText(SalaryLabel, vm.SalaryDisplay);
        ApplySavedState(vm, updateNotes: false);
        ApplyViewedState(vm);
        ApplySelectionState(vm);
        SetVisible(AiButtonBorder, vm.CanUseAi);

        SetText(CompanyLabel, vm.Company);
        UpdateMetaRow(vm);

        bool hasDates = vm.HasDatesDisplay;
        SetVisible(DatesLabel, hasDates);
        if (hasDates)
        {
            SetText(DatesLabel, vm.DatesDisplay);
        }

        bool isArchived = !vm.IsActive;
        SetVisible(ArchivedBadge, isArchived);
        if (isArchived)
        {
            SetText(ArchivedLabel, vm.StatusText);
        }

        bool hasAddress = vm.HasAddress;
        SetVisible(AddressRow, hasAddress);
        if (hasAddress)
        {
            SetText(AddressLabel, vm.AddressDisplay);
            bool canShowOnMap = vm.CanShowOnMap;
            SetVisible(MapToggleLabel, canShowOnMap);
            if (canShowOnMap)
            {
                SetText(MapToggleLabel, vm.MapToggleText);
            }
        }
        else
        {
            SetVisible(MapToggleLabel, false);
        }

        SetText(DescriptionLabel, vm.Description);
        UpdateNotesLabel(vm);
        UpdateSkillChips(vm);
        UpdateSourceRow(vm);
        UpdateDetailsToggle(vm);
        UpdateMapSection();
        UpdateDetailsPanel();
    }

    private void ResetUnboundState()
    {
        InvalidateCachedVisualState();
        if (_hasActiveAnimation)
        {
            this.AbortAnimation(DismissCollapseAnimName);
            this.AbortAnimation(ViewedTransitionAnimName);
            CardBorder.CancelAnimations();
            _hasActiveAnimation = false;
        }

        if (HeightRequest != -1)
        {
            HeightRequest = -1;
        }

        CardBorder.IsVisible = true;
        CardBorder.TranslationX = 0;
        CardBorder.Opacity = 1.0;
        TitleLabel.Text = string.Empty;
        SalaryLabel.Text = string.Empty;
        CompanyLabel.Text = string.Empty;
        if (MetaLabel.FormattedText is not null)
        {
            MetaLabel.FormattedText = null;
        }

        MetaLabel.Text = string.Empty;
        DatesLabel.IsVisible = false;
        DatesLabel.Text = string.Empty;
        ArchivedBadge.IsVisible = false;
        AddressRow.IsVisible = false;
        MapToggleLabel.IsVisible = false;
        DescriptionLabel.Text = string.Empty;
        NotesLabel.Text = string.Empty;
        NotesLabel.IsVisible = false;
        SelectBorder.IsVisible = false;
        SelectBorder.Stroke = s_heartMutedBrush;
        SelectBorder.BackgroundColor = Colors.Transparent;
        SelectBorder.Opacity = 1.0;
        SelectIconLabel.IsVisible = false;
        AiTextLabel.Text = "ШІ-аналіз";
        SkillsRow.IsVisible = false;
        SkillChip0.IsVisible = false;
        SkillChip1.IsVisible = false;
        SkillChip2.IsVisible = false;
        MoreSkillsChip.IsVisible = false;
        SourceLabel.Text = string.Empty;
        SourceExternalIcon.IsVisible = false;
        SourceRow.GestureRecognizers.Remove(_sourceTapRecognizer);
        if (HeartPath.Scale != 1.0)
        {
            HeartPath.CancelAnimations();
            HeartPath.Scale = 1.0;
        }

        HeartPath.Fill = Brush.Transparent;
        HeartPath.Stroke = s_heartMutedBrush;
        ViewedBorder.BackgroundColor = Colors.Transparent;
        ViewedIconLabel.Text = Icons.Eye;
        ViewedIconLabel.TextColor = s_palette.TextMuted;
        CardBorder.BackgroundColor = s_palette.BgSurface;
        ReleaseMapHost();
        DetailsHost.Content = null;
        DetailsHost.IsVisible = false;
    }

    private void ApplySalaryTypographyAndColor(VacancyItemViewModel vm, bool isViewed)
    {
        bool hasSalary = vm.HasSalary;
        if (_boundHasSalary != hasSalary)
        {
            _boundHasSalary = hasSalary;
            SalaryLabel.FontFamily = hasSalary ? "OpenSansSemibold" : "OpenSansRegular";
            SalaryLabel.FontSize = hasSalary ? 14.5 : 12;
        }

        CardPalette p = s_palette;
        SalaryLabel.TextColor = isViewed
            ? p.TextSecondary
            : (hasSalary ? p.TextPrimary : p.TextMuted);
    }

    private void ApplySelectionState(VacancyItemViewModel vm)
    {
        bool isSelectionMode = vm.IsSelectionModeActive;
        bool selected = vm.IsSelected;
        bool locked = vm.IsSelectionLocked;

        SetText(AiTextLabel, vm.SelectionBadgeText);

        if (!isSelectionMode && _boundSelectionMode == false)
        {
            return;
        }

        if (_boundSelectionMode != isSelectionMode)
        {
            _boundSelectionMode = isSelectionMode;
            SetVisible(SelectBorder, isSelectionMode);
        }

        if (!isSelectionMode)
        {
            return;
        }

        CardPalette p = s_palette;
        if (_boundIsSelected != selected)
        {
            _boundIsSelected = selected;
            SelectBorder.Stroke = selected ? s_heartPrimaryBrush : s_heartMutedBrush;
            SelectBorder.BackgroundColor = selected ? p.PrimarySurface : Colors.Transparent;
            SetVisible(SelectIconLabel, selected);
            SemanticProperties.SetDescription(SelectBorder, vm.SelectionHintText);
        }

        if (_boundIsSelectionLocked != locked)
        {
            _boundIsSelectionLocked = locked;
            SelectBorder.Opacity = locked ? 0.4 : 1.0;
        }
    }

    private void ApplySavedState(VacancyItemViewModel vm, bool updateNotes = true)
    {
        bool canSave = vm.CanSave;
        if (_boundCanSave != canSave)
        {
            _boundCanSave = canSave;
            SetVisible(HeartHitTarget, canSave);
        }

        bool isSaved = vm.IsSaved;
        if (_boundIsSaved != isSaved)
        {
            _boundIsSaved = isSaved;
            if (isSaved)
            {
                HeartPath.Fill = s_heartPrimaryBrush;
                HeartPath.Stroke = s_heartPrimaryBrush;
            }
            else
            {
                HeartPath.Fill = Brush.Transparent;
                HeartPath.Stroke = s_heartMutedBrush;
            }

            SemanticProperties.SetDescription(HeartHitTarget, vm.SaveButtonText);
        }

        if (updateNotes)
        {
            UpdateNotesLabel(vm);
        }
    }

    /// <summary>
    /// Нотатка подвійно призначена: показує збережену нотатку або запрошує додати першу.
    /// Тап по ній відкриває редактор (FR-005); для незбережених вакансій рядок прихований.
    /// </summary>
    private void UpdateNotesLabel(VacancyItemViewModel vm)
    {
        bool canEdit = vm.CanEditNotes;
        SetVisible(NotesLabel, canEdit);
        if (!canEdit)
        {
            return;
        }

        SetText(NotesLabel, vm.NotesDisplay ?? "＋ Додати нотатку");
        SemanticProperties.SetDescription(NotesLabel,
            vm.HasNotes ? "Натисніть, щоб редагувати нотатку" : "Натисніть, щоб додати нотатку");
    }

    private void ApplyViewedState(VacancyItemViewModel vm, bool animate = false)
    {
        if (_hasActiveAnimation)
        {
            this.AbortAnimation(ViewedTransitionAnimName);
        }

        CardPalette p = s_palette;
        bool isActive = vm.IsActive;
        if (_boundIsActive != isActive)
        {
            _boundIsActive = isActive;
            CardBorder.Opacity = isActive ? 1.0 : 0.74;
        }

        bool canMarkViewed = vm.CanMarkViewed;
        if (_boundCanMarkViewed != canMarkViewed)
        {
            _boundCanMarkViewed = canMarkViewed;
            SetVisible(ViewedBorder, canMarkViewed);
        }

        bool isViewed = canMarkViewed && vm.IsViewed;
        bool viewedChanged = _boundIsViewed != isViewed;
        bool salaryChanged = _boundHasSalary != vm.HasSalary;

        if (!animate && !viewedChanged && !salaryChanged)
        {
            return;
        }

        _boundIsViewed = isViewed;

        Color targetBg = isViewed ? p.TonalSurface : p.BgSurface;
        Color targetTitle = isViewed ? p.TextSecondary : p.TextPrimary;
        Color targetSalary = isViewed ? p.TextSecondary : (vm.HasSalary ? p.TextPrimary : p.TextMuted);
        Color targetCompany = isViewed ? p.TextMuted : p.TextSecondary;
        Color targetDesc = isViewed ? p.TextMuted : p.TextSecondary;

        if (viewedChanged)
        {
            if (isViewed)
            {
                ViewedBorder.BackgroundColor = p.BgSurface;
                ViewedIconLabel.Text = Icons.EyeOff;
                ViewedIconLabel.TextColor = p.TextSecondary;
            }
            else
            {
                ViewedBorder.BackgroundColor = Colors.Transparent;
                ViewedIconLabel.Text = Icons.Eye;
                ViewedIconLabel.TextColor = p.TextMuted;
            }

            if (canMarkViewed)
            {
                SemanticProperties.SetDescription(ViewedBorder, vm.ViewedButtonText);
            }
        }

        if (!animate)
        {
            if (viewedChanged)
            {
                CardBorder.BackgroundColor = targetBg;
                TitleLabel.TextColor = targetTitle;
                CompanyLabel.TextColor = targetCompany;
                DescriptionLabel.TextColor = targetDesc;
            }

            ApplySalaryTypographyAndColor(vm, isViewed);
            return;
        }

        Color startBg = CardBorder.BackgroundColor ?? (isViewed ? p.BgSurface : p.TonalSurface);
        Color startTitle = TitleLabel.TextColor ?? (isViewed ? p.TextPrimary : p.TextSecondary);
        Color startSalary = SalaryLabel.TextColor ?? (isViewed ? p.TextPrimary : p.TextSecondary);
        Color startCompany = CompanyLabel.TextColor ?? (isViewed ? p.TextSecondary : p.TextMuted);
        Color startDesc = DescriptionLabel.TextColor ?? (isViewed ? p.TextSecondary : p.TextMuted);

        if (!isViewed && salaryChanged)
        {
            ApplySalaryTypographyAndColor(vm, isViewed: false);
        }

        _hasActiveAnimation = true;
        Animation transition = new(
            v =>
            {
                float t = (float)v;
                CardBorder.BackgroundColor = LerpColor(startBg, targetBg, t);
                TitleLabel.TextColor = LerpColor(startTitle, targetTitle, t);
                SalaryLabel.TextColor = LerpColor(startSalary, targetSalary, t);
                CompanyLabel.TextColor = LerpColor(startCompany, targetCompany, t);
                DescriptionLabel.TextColor = LerpColor(startDesc, targetDesc, t);
            },
            0.0,
            1.0,
            Easing.CubicOut);

        transition.Commit(this, ViewedTransitionAnimName, rate: 16, length: 220);
    }

    private static Color LerpColor(Color from, Color to, float t) =>
        new(
            from.Red + (to.Red - from.Red) * t,
            from.Green + (to.Green - from.Green) * t,
            from.Blue + (to.Blue - from.Blue) * t,
            from.Alpha + (to.Alpha - from.Alpha) * t);

    private void UpdateMetaRow(VacancyItemViewModel vm)
    {
        CardPalette p = s_palette;
        if (vm.HasDistanceText && !string.IsNullOrWhiteSpace(vm.DistanceText))
        {
            MetaLabel.Text = null;
            MetaLabel.FormattedText = new FormattedString
            {
                Spans =
                {
                    new Span { Text = $"{vm.CategoryDisplay} · ", TextColor = p.TextMuted },
                    new Span { Text = vm.DistanceText, TextColor = p.TextSecondary }
                }
            };
        }
        else
        {
            if (MetaLabel.FormattedText is not null)
            {
                MetaLabel.FormattedText = null;
                MetaLabel.TextColor = p.TextMuted;
            }

            SetText(MetaLabel, vm.CategoryDisplay);
        }
    }

    private void UpdateSkillChips(VacancyItemViewModel vm)
    {
        IReadOnlyList<string> skills = vm.VisibleSkills;
        bool hasMore = vm.HasMoreSkills;
        bool showRow = skills.Count > 0 || hasMore;
        SetVisible(SkillsRow, showRow);

        if (!showRow)
        {
            SetVisible(SkillChip0, false);
            SetVisible(SkillChip1, false);
            SetVisible(SkillChip2, false);
            SetVisible(MoreSkillsChip, false);
            return;
        }

        double maxChipWidth = skills.Count >= 3 ? 86 : 112;
        bool widthChanged = maxChipWidth != _boundMaxChipWidth;
        if (widthChanged)
        {
            _boundMaxChipWidth = maxChipWidth;
        }

        SetSkillChip(SkillChip0, SkillLabel0, skills, 0, maxChipWidth, widthChanged);
        SetSkillChip(SkillChip1, SkillLabel1, skills, 1, maxChipWidth, widthChanged);
        SetSkillChip(SkillChip2, SkillLabel2, skills, 2, maxChipWidth, widthChanged);

        if (hasMore && !string.IsNullOrEmpty(vm.MoreSkillsText))
        {
            SetText(MoreSkillsLabel, vm.MoreSkillsText);
            SetVisible(MoreSkillsChip, true);
        }
        else
        {
            SetVisible(MoreSkillsChip, false);
        }
    }

    private static void SetSkillChip(Border chip, Label label, IReadOnlyList<string> skills, int index, double maxWidth, bool widthChanged)
    {
        if (index < skills.Count)
        {
            if (widthChanged || label.MaximumWidthRequest != maxWidth)
            {
                label.MaximumWidthRequest = maxWidth;
            }

            SetText(label, skills[index]);
            SetVisible(chip, true);
        }
        else
        {
            SetVisible(chip, false);
        }
    }

    private void UpdateSourceRow(VacancyItemViewModel vm)
    {
        SetText(SourceLabel, vm.SourceText ?? string.Empty);
        bool hasSourceUrl = vm.HasSourceUrl;
        if (_boundHasSourceUrl == hasSourceUrl)
        {
            return;
        }

        _boundHasSourceUrl = hasSourceUrl;
        if (hasSourceUrl)
        {
            SourceLabel.FontFamily = "OpenSansSemibold";
            SetVisible(SourceExternalIcon, true);
            if (!SourceRow.GestureRecognizers.Contains(_sourceTapRecognizer))
            {
                SourceRow.GestureRecognizers.Add(_sourceTapRecognizer);
            }
        }
        else
        {
            SourceLabel.FontFamily = "OpenSansRegular";
            SetVisible(SourceExternalIcon, false);
            SourceRow.GestureRecognizers.Remove(_sourceTapRecognizer);
        }
    }

    private void UpdateDetailsToggle(VacancyItemViewModel vm)
    {
        bool expanded = vm.IsDetailsExpanded;
        if (_boundIsDetailsExpanded == expanded)
        {
            return;
        }

        _boundIsDetailsExpanded = expanded;
        CardPalette p = s_palette;
        if (expanded)
        {
            DetailsChevronLabel.Text = Icons.ChevronUp;
            DetailsChevronLabel.TextColor = p.Primary;
        }
        else
        {
            DetailsChevronLabel.Text = Icons.ChevronDown;
            DetailsChevronLabel.TextColor = p.TextMuted;
        }

        SemanticProperties.SetDescription(DetailsChevronLabel, vm.DetailsToggleText);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => HandleViewModelPropertyChanged(e.PropertyName));
            return;
        }

        HandleViewModelPropertyChanged(e.PropertyName);
    }

    private void HandleViewModelPropertyChanged(string? propertyName)
    {
        if (_currentViewModel is null)
        {
            return;
        }

        switch (propertyName)
        {
            case nameof(VacancyItemViewModel.IsSaved):
                ApplySavedState(_currentViewModel);
                break;
            case nameof(VacancyItemViewModel.CanSave):
                ApplySavedState(_currentViewModel);
                break;
            case nameof(VacancyItemViewModel.IsSelected):
            case nameof(VacancyItemViewModel.IsSelectionLocked):
            case nameof(VacancyItemViewModel.SelectionBadgeText):
            case nameof(VacancyItemViewModel.IsSelectionModeActive):
                ApplySelectionState(_currentViewModel);
                break;
            case nameof(VacancyItemViewModel.CanUseAi):
                AiButtonBorder.IsVisible = _currentViewModel.CanUseAi;
                break;
            case nameof(VacancyItemViewModel.Notes):
            case nameof(VacancyItemViewModel.CanEditNotes):
                UpdateNotesLabel(_currentViewModel);
                break;
            case nameof(VacancyItemViewModel.CanMarkViewed):
                ApplyViewedState(_currentViewModel);
                if (_currentViewModel.IsDetailsExpanded)
                {
                    UpdateDetailsPanel();
                }

                break;
            case nameof(VacancyItemViewModel.IsViewed):
                ApplyViewedState(_currentViewModel, animate: true);
                if (_currentViewModel.IsDetailsExpanded)
                {
                    UpdateDetailsPanel();
                }

                break;
            case nameof(VacancyItemViewModel.IsDismissing):
                if (_currentViewModel.IsDismissing)
                {
                    _ = AnimateSlideDismissAsync();
                }
                else
                {
                    this.AbortAnimation(DismissCollapseAnimName);
                    HeightRequest = -1;
                    CardBorder.CancelAnimations();
                    CardBorder.IsVisible = true;
                    CardBorder.TranslationX = 0;
                    CardBorder.Opacity = _currentViewModel.IsActive ? 1.0 : 0.74;
                    _boundIsActive = _currentViewModel.IsActive;
                    _hasActiveAnimation = false;
                }

                break;
            case nameof(VacancyItemViewModel.DistanceText):
            case nameof(VacancyItemViewModel.HasDistanceText):
                UpdateMetaRow(_currentViewModel);
                break;
            case nameof(VacancyItemViewModel.IsMapExpanded):
            case nameof(VacancyItemViewModel.IsLoadingMap):
            case nameof(VacancyItemViewModel.MapHtml):
            case nameof(VacancyItemViewModel.MapErrorMessage):
            case nameof(VacancyItemViewModel.HasMapError):
                MapToggleLabel.Text = _currentViewModel.MapToggleText;
                UpdateMapSection();
                break;
            case nameof(VacancyItemViewModel.IsDetailsExpanded):
                ApplyViewedState(_currentViewModel);
                UpdateDetailsToggle(_currentViewModel);
                UpdateDetailsPanel();
                break;
        }
    }

    private void UpdateMapSection()
    {
        if (_currentViewModel is not { HasAddress: true, IsMapExpanded: true } vm)
        {
            if (CardMapHost.Content is null && !CardMapHost.IsVisible && _mapWebView is null)
            {
                return;
            }

            ReleaseMapHost();
            return;
        }

        CardPalette p = s_palette;

        if (!string.IsNullOrEmpty(vm.MapHtml))
        {
            if (_mapWebView is null)
            {
                _mapWebView = new WebView
                {
                    HeightRequest = 190,
                    HorizontalOptions = LayoutOptions.Fill
                };
            }

            CardMapHost.Content = BuildMapContainer(vm, _mapWebView, p);
            _mapWebView.Source = new HtmlWebViewSource { Html = vm.MapHtml };
            CardMapHost.IsVisible = true;
            return;
        }

        ReleaseMapWebViewOnly();

        if (vm.IsLoadingMap)
        {
            CardMapHost.Content = BuildMapLoadingBanner(p);
            CardMapHost.IsVisible = true;
            return;
        }

        if (vm.HasMapError && !string.IsNullOrWhiteSpace(vm.MapErrorMessage))
        {
            CardMapHost.Content = BuildMapErrorBanner(vm.MapErrorMessage, p);
            CardMapHost.IsVisible = true;
            return;
        }

        CardMapHost.Content = null;
        CardMapHost.IsVisible = false;
    }

    private static Border BuildMapLoadingBanner(CardPalette p) =>
        new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            StrokeThickness = 0,
            BackgroundColor = p.TonalSurface,
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 2),
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new ActivityIndicator
                    {
                        IsRunning = true,
                        Color = p.Primary,
                        HeightRequest = 14,
                        WidthRequest = 14,
                        VerticalOptions = LayoutOptions.Center
                    },
                    new Label
                    {
                        Text = "Завантаження мапи...",
                        FontSize = 11,
                        TextColor = p.TextSecondary,
                        BackgroundColor = Colors.Transparent,
                        VerticalOptions = LayoutOptions.Center
                    }
                }
            }
        };

    private static Border BuildMapErrorBanner(string message, CardPalette p) =>
        new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            StrokeThickness = 1,
            Stroke = p.Danger,
            BackgroundColor = p.DangerSurface,
            Padding = new Thickness(8, 4),
            Margin = new Thickness(0, 2),
            Content = new Label
            {
                Text = message,
                TextColor = p.Danger,
                BackgroundColor = Colors.Transparent,
                FontSize = 11
            }
        };

    private static Border BuildMapContainer(VacancyItemViewModel vm, WebView webView, CardPalette p)
    {
        Grid headerGrid = new()
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            ],
            ColumnSpacing = 6
        };

        Label pin = new()
        {
            Text = Icons.MapPin,
            FontFamily = Icons.FontFamily,
            FontSize = 12,
            TextColor = p.Primary,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center
        };

        Label addr = new()
        {
            Text = vm.AddressDisplay,
            FontSize = 11,
            FontFamily = "OpenSansSemibold",
            TextColor = p.TextPrimary,
            BackgroundColor = Colors.Transparent,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center
        };

        Label coords = new()
        {
            Text = vm.MapCoordinatesDisplay,
            FontSize = 10,
            TextColor = p.TextMuted,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center
        };

        Border closeBtn = new()
        {
            WidthRequest = 24,
            HeightRequest = 24,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Content = new Label
            {
                Text = Icons.X,
                FontFamily = Icons.FontFamily,
                FontSize = 13,
                TextColor = p.TextMuted,
                BackgroundColor = Colors.Transparent,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        };
        TapGestureRecognizer closeTap = new();
        closeTap.Tapped += (_, _) =>
        {
            if (vm.ToggleMapCommand.CanExecute(null))
            {
                vm.ToggleMapCommand.Execute(null);
            }
        };
        closeBtn.GestureRecognizers.Add(closeTap);

        Grid.SetColumn(pin, 0);
        Grid.SetColumn(addr, 1);
        Grid.SetColumn(coords, 2);
        Grid.SetColumn(closeBtn, 3);
        headerGrid.Children.Add(pin);
        headerGrid.Children.Add(addr);
        headerGrid.Children.Add(coords);
        headerGrid.Children.Add(closeBtn);

        Border headerBar = new()
        {
            StrokeThickness = 0,
            BackgroundColor = p.BgRail,
            Padding = new Thickness(10, 6),
            Content = headerGrid
        };

        Border card = new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            StrokeThickness = 1,
            Stroke = new SolidColorBrush(p.CardBorder),
            BackgroundColor = p.BgSurface,
            Margin = new Thickness(0, 2, 0, 4),
            Padding = 0,
            Content = new VerticalStackLayout
            {
                Spacing = 0,
                Children = { headerBar, webView }
            }
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        return card;
    }

    private void ReleaseMapHost()
    {
        ReleaseMapWebViewOnly();
        CardMapHost.Content = null;
        CardMapHost.IsVisible = false;
    }

    private void ReleaseMapWebViewOnly()
    {
        if (_mapWebView is not null)
        {
            CardMapHost.Content = null;
            _mapWebView = null;
        }
    }

    private void UpdateDetailsPanel()
    {
        if (_currentViewModel is null || !_currentViewModel.IsDetailsExpanded)
        {
            if (DetailsHost.Content is null && !DetailsHost.IsVisible)
            {
                return;
            }

            if (DetailsHost.Content is not null)
            {
                DetailsHost.Content = null;
            }

            DetailsHost.IsVisible = false;
            return;
        }

        CardPalette p = s_palette;
        VerticalStackLayout stack = new() { Spacing = 6 };

        stack.Children.Add(new Label
        {
            Text = "Повні характеристики вакансії",
            FontFamily = "OpenSansSemibold",
            FontSize = 13,
            TextColor = p.TextPrimary,
            BackgroundColor = Colors.Transparent
        });

        AddMutedLine(stack, $"Категорія: {_currentViewModel.CategoryDisplay}", p);

        if (_currentViewModel.HasSchedule)
        {
            AddMutedLine(stack, $"Графік: {_currentViewModel.Schedule}", p);
        }

        if (_currentViewModel.HasExperience)
        {
            AddMutedLine(stack, $"Досвід: {_currentViewModel.Experience}", p);
        }

        if (_currentViewModel.HasFullAddress)
        {
            AddMutedLine(stack, $"Адреса: {_currentViewModel.FullAddress}", p);
        }

        stack.Children.Add(new BoxView
        {
            HeightRequest = 1,
            Color = p.Divider,
            BackgroundColor = Colors.Transparent,
            Margin = new Thickness(0, 2)
        });

        stack.Children.Add(new Label
        {
            Text = "Повний опис",
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            TextColor = p.TextPrimary,
            BackgroundColor = Colors.Transparent
        });

        stack.Children.Add(new Label
        {
            Text = _currentViewModel.Description,
            FontSize = 12,
            TextColor = p.TextSecondary,
            BackgroundColor = Colors.Transparent
        });

        bool isViewed = _currentViewModel.IsViewed;
        Border panel = new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = isViewed ? 1 : 0,
            Stroke = isViewed ? s_cardBorderBrush : Brush.Transparent,
            BackgroundColor = isViewed ? p.BgSurface : p.TonalSurface,
            Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 2, 0, 0),
            Content = stack
        };

        DetailsHost.Content = panel;
        DetailsHost.IsVisible = true;
    }

    private static void AddMutedLine(VerticalStackLayout stack, string text, CardPalette p) =>
        stack.Children.Add(new Label
        {
            Text = text,
            FontSize = 12,
            TextColor = p.TextSecondary,
            BackgroundColor = Colors.Transparent
        });

    private void OnToggleDetailsTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { ToggleDetailsCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private async Task AnimateSlideDismissAsync()
    {
        _hasActiveAnimation = true;
        this.AbortAnimation(ViewedTransitionAnimName);
        this.AbortAnimation(DismissCollapseAnimName);
        CardBorder.CancelAnimations();

        double startHeight = Height > 0 ? Height : (CardBorder.Height > 0 ? CardBorder.Height + 10 : 0);

        await Task.WhenAll(
            CardBorder.TranslateToAsync(56, 0, 150, Easing.CubicIn),
            CardBorder.FadeToAsync(0, 150, Easing.CubicIn));

        if (_currentViewModel is not { IsDismissing: true } || startHeight <= 0)
        {
            return;
        }

        CardBorder.IsVisible = false;
        HeightRequest = startHeight;

        Animation collapse = new(
            v => HeightRequest = v,
            startHeight,
            0,
            Easing.CubicOut);
        collapse.Commit(this, DismissCollapseAnimName, rate: 16, length: 140);
    }

    private void OnToggleViewedTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { ToggleViewedCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private void OnToggleSelectionTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { ToggleSelectionCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private void OnToggleSaveTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { ToggleSaveCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
            _ = AnimateHeartPopAsync();
        }
    }

    /// <summary>
    /// Редагування нотатки (FR-005): нативний діалог живе в UI-проєкті, бізнес-логіка — у VM,
    /// щоб залишатися покритою тестами, які виконуються в CI без MAUI workload.
    /// </summary>
    private async void OnEditNotesTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is not { CanEditNotes: true } vm)
        {
            return;
        }

        Page? page = Shell.Current?.CurrentPage ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null)
        {
            return;
        }

        string? notes = await page.DisplayPromptAsync(
            "Нотатка до вакансії",
            "Введіть нотатку (порожнє значення очищує її):",
            accept: "Зберегти",
            cancel: "Скасувати",
            initialValue: vm.Notes,
            maxLength: 500);

        if (notes is not null)
        {
            await vm.EditNotesCommand.ExecuteAsync(notes);
        }
    }

    private async Task AnimateHeartPopAsync()
    {
        HeartPath.CancelAnimations();
        if (await HeartPath.ScaleToAsync(1.22, 80, Easing.CubicOut))
        {
            return;
        }

        await HeartPath.ScaleToAsync(1.0, 90, Easing.CubicIn);
    }

    private void OnToggleMapTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { ToggleMapCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private void OnOpenSourceTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { HasSourceUrl: true, OpenSourceCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private void OnAnalyzeWithAiTapped(object? sender, TappedEventArgs e)
    {
        if (_currentViewModel is { AnalyzeWithAiCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }
    }

    private void OnSelectionLimitReached(object? sender, EventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => _ = ShakeSelectionAsync());
            return;
        }

        _ = ShakeSelectionAsync();
    }

    private async Task ShakeSelectionAsync()
    {
        SelectBorder.CancelAnimations();
        for (int i = 0; i < 2; i++)
        {
            await SelectBorder.TranslateToAsync(-4, 0, 60, Easing.Linear);
            await SelectBorder.TranslateToAsync(4, 0, 60, Easing.Linear);
        }

        await SelectBorder.TranslateToAsync(0, 0, 60, Easing.Linear);
    }
}
