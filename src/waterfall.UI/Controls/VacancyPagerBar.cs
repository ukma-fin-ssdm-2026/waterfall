using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using Waterfall.Client.ViewModels;

namespace waterfall.UI.Controls;

/// <summary>
/// Спільна панель навігації по сторінках списку вакансій для «Каталогу» та «Бази вакансій» (FR-011 / US-001 AC-2).
/// Компактна однорядкова панель: «Перша / Назад / Сторінка X з Y / На сторінці (20 | 50 | 100) / Далі / Остання».
/// </summary>
public sealed class VacancyPagerBar : ContentView
{
    public static readonly BindableProperty PagerProperty =
        BindableProperty.Create(
            nameof(Pager),
            typeof(VacancyPager),
            typeof(VacancyPagerBar),
            propertyChanged: static (bindable, oldValue, newValue) =>
                ((VacancyPagerBar)bindable).OnPagerChanged(oldValue as VacancyPager, newValue as VacancyPager));

    public static readonly BindableProperty SummaryTextProperty =
        BindableProperty.Create(
            nameof(SummaryText),
            typeof(string),
            typeof(VacancyPagerBar),
            propertyChanged: static (bindable, _, _) => ((VacancyPagerBar)bindable).SyncSummary());

    private readonly Button _firstBtn;
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private readonly Button _lastBtn;
    private readonly Label _pageLabel;
    private readonly Label _summaryLabel;
    private readonly Picker _pageSizePicker;
    private bool _isSyncingPageSize;

    public VacancyPagerBar()
    {
        bool isPhone = DeviceInfo.Idiom == DeviceIdiom.Phone;

        IsVisible = false;
        Padding = new Thickness(12, 4, 12, 12);

        _firstBtn = CreateNavButton("«", "Перша сторінка", isPhone, static p => p?.FirstPageCommand.Execute(null));
        _prevBtn = CreateNavButton("‹", "Попередня сторінка", isPhone, static p => p?.PrevPageCommand.Execute(null));
        _nextBtn = CreateNavButton("›", "Наступна сторінка", isPhone, static p => p?.NextPageCommand.Execute(null));
        _lastBtn = CreateNavButton("»", "Остання сторінка", isPhone, static p => p?.LastPageCommand.Execute(null));

        _pageLabel = new Label
        {
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            FontFamily = "OpenSansSemibold",
            FontSize = 12
        };
        _pageLabel.SetDynamicResource(Label.TextColorProperty, "White");

        _summaryLabel = new Label
        {
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            FontSize = 10.5,
            IsVisible = false
        };
        _summaryLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        VerticalStackLayout centerStack = new()
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children = { _pageLabel, _summaryLabel }
        };

        HorizontalStackLayout prevGroup = new()
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { _firstBtn, _prevBtn }
        };

        List<string> pageSizeLabels = VacancyPager.AllowedPageSizes
            .Select(size => isPhone ? size.ToString() : $"{size} / стор.")
            .ToList();

        _pageSizePicker = new Picker
        {
            ItemsSource = pageSizeLabels,
            SelectedIndex = 0,
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            HeightRequest = 34,
            MinimumHeightRequest = 34,
            WidthRequest = isPhone ? 64 : 106,
            VerticalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            BackgroundColor = Colors.Transparent
        };
        _pageSizePicker.SetDynamicResource(Picker.TextColorProperty, "White");
        SemanticProperties.SetDescription(_pageSizePicker, "Вакансій на сторінці");
        _pageSizePicker.SelectedIndexChanged += OnPageSizeSelectedIndexChanged;

        Border pageSizeBorder = new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            StrokeThickness = 1,
            HeightRequest = 34,
            Padding = new Thickness(6, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = _pageSizePicker
        };
        pageSizeBorder.SetDynamicResource(Border.StrokeProperty, "SecondaryBrush");
        pageSizeBorder.SetDynamicResource(VisualElement.BackgroundColorProperty, "DarkBg2");

        HorizontalStackLayout nextGroup = new()
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { _nextBtn, _lastBtn }
        };

        Grid navRow = new()
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            ],
            ColumnSpacing = isPhone ? 6 : 8,
            VerticalOptions = LayoutOptions.Center
        };
        Grid.SetColumn(prevGroup, 0);
        Grid.SetColumn(centerStack, 1);
        Grid.SetColumn(pageSizeBorder, 2);
        Grid.SetColumn(nextGroup, 3);
        navRow.Children.Add(prevGroup);
        navRow.Children.Add(centerStack);
        navRow.Children.Add(pageSizeBorder);
        navRow.Children.Add(nextGroup);

        Border container = new()
        {
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            StrokeThickness = 1,
            Margin = Thickness.Zero,
            Padding = new Thickness(8, 6),
            Content = navRow
        };
        container.SetDynamicResource(Border.StrokeProperty, "CardBorderBrush");
        container.SetDynamicResource(VisualElement.BackgroundColorProperty, "DarkBg1");

        Content = container;
    }

    public VacancyPager? Pager
    {
        get => (VacancyPager?)GetValue(PagerProperty);
        set => SetValue(PagerProperty, value);
    }

    public string? SummaryText
    {
        get => (string?)GetValue(SummaryTextProperty);
        set => SetValue(SummaryTextProperty, value);
    }

    private Button CreateNavButton(string text, string accessibleDescription, bool isPhone, Action<VacancyPager?> action)
    {
        Thickness padding = isPhone ? new Thickness(6, 0) : new Thickness(9, 2);
        double minWidth = isPhone ? 30 : 34;

        Button button = new()
        {
            Text = text,
            FontSize = 13,
            FontFamily = "OpenSansSemibold",
            CornerRadius = 8,
            BorderWidth = 1,
            Padding = padding,
            HeightRequest = 34,
            MinimumHeightRequest = 34,
            MinimumWidthRequest = minWidth
        };
        if (Application.Current?.Resources.TryGetValue("CardAction", out object? styleObj) == true && styleObj is Style cardAction)
        {
            button.Style = cardAction;
            button.FontSize = 13;
            button.Padding = padding;
            button.HeightRequest = 34;
            button.MinimumHeightRequest = 34;
            button.MinimumWidthRequest = minWidth;
        }
        else
        {
            button.SetDynamicResource(VisualElement.BackgroundColorProperty, "DarkBg1");
            button.SetDynamicResource(Button.TextColorProperty, "White");
            button.SetDynamicResource(Button.BorderColorProperty, "Secondary");
        }

        SemanticProperties.SetDescription(button, accessibleDescription);
        button.Clicked += (_, _) => action(Pager);
        return button;
    }

    private void OnPageSizeSelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_isSyncingPageSize)
        {
            return;
        }

        int index = _pageSizePicker.SelectedIndex;
        if (index < 0 || index >= VacancyPager.AllowedPageSizes.Count)
        {
            return;
        }

        Pager?.SetPageSizeCommand.Execute(VacancyPager.AllowedPageSizes[index]);
    }

    private void OnPagerChanged(VacancyPager? oldPager, VacancyPager? newPager)
    {
        if (oldPager is not null)
        {
            oldPager.PropertyChanged -= OnPagerPropertyChanged;
        }

        if (newPager is not null)
        {
            newPager.PropertyChanged += OnPagerPropertyChanged;
        }

        SyncAll();
    }

    private void OnPagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(SyncAll);
            return;
        }

        SyncAll();
    }

    private void SyncAll()
    {
        VacancyPager? pager = Pager;
        if (pager is null)
        {
            IsVisible = false;
            return;
        }

        IsVisible = pager.IsPagerVisible;
        _firstBtn.IsEnabled = pager.HasPreviousPage;
        _prevBtn.IsEnabled = pager.HasPreviousPage;
        _nextBtn.IsEnabled = pager.HasNextPage;
        _lastBtn.IsEnabled = pager.HasNextPage;
        _pageLabel.Text = pager.PageText;

        _isSyncingPageSize = true;
        try
        {
            int targetIndex = -1;
            for (int i = 0; i < VacancyPager.AllowedPageSizes.Count; i++)
            {
                if (VacancyPager.AllowedPageSizes[i] == pager.PageSize)
                {
                    targetIndex = i;
                    break;
                }
            }

            if (targetIndex >= 0 && _pageSizePicker.SelectedIndex != targetIndex)
            {
                _pageSizePicker.SelectedIndex = targetIndex;
            }
        }
        finally
        {
            _isSyncingPageSize = false;
        }

        SyncSummary();
    }

    private void SyncSummary()
    {
        string? summary = SummaryText;
        bool hasSummary = !string.IsNullOrWhiteSpace(summary);
        _summaryLabel.IsVisible = hasSummary;
        _summaryLabel.Text = summary ?? string.Empty;
    }
}
