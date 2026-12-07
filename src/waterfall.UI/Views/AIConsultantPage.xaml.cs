// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Collections.Specialized;
using System.ComponentModel;
using Waterfall.Client.ViewModels;

namespace waterfall.UI.Views;

public partial class AIConsultantPage : ContentPage, IHostedPage
{
    private const double PinToBottomThreshold = 56;
    private static readonly TimeSpan StreamScrollThrottle = TimeSpan.FromMilliseconds(90);

    private readonly AIConsultantViewModel _viewModel;
    private AIChatMessageViewModel? _trackedMessage;
    private bool _isPinnedToBottom = true;
    private bool _scrollDispatchPending;
    private DateTime _lastAutoScrollUtc = DateTime.MinValue;

    public AIConsultantPage(AIConsultantViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        viewModel.Messages.CollectionChanged += OnMessagesChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AIConsultantViewModel.InputText) && string.IsNullOrEmpty(_viewModel.InputText))
        {
            // На WinUI програмне очищення Entry через Binding інколи відстає під час активного фокусу.
            Dispatcher.Dispatch(() =>
            {
                if (string.IsNullOrEmpty(_viewModel.InputText) && !string.IsNullOrEmpty(ChatInputEntry.Text))
                {
                    ChatInputEntry.Text = string.Empty;
                }
            });
        }
        else if (e.PropertyName == nameof(AIConsultantViewModel.IsThinking) && !_viewModel.IsThinking && _isPinnedToBottom)
        {
            ScrollToBottom(animated: false, force: true);
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            DetachTrackedMessage();
            _isPinnedToBottom = true;
            return;
        }

        if (e.Action != NotifyCollectionChangedAction.Add || _viewModel.Messages.Count == 0)
        {
            return;
        }

        AIChatMessageViewModel last = _viewModel.Messages[^1];
        if (last.IsUser)
        {
            // Користувач щойно надіслав нове повідомлення — знову прикріплюємо прокрутку донизу.
            _isPinnedToBottom = true;
        }

        AttachTrackedMessage(last);

        if (_isPinnedToBottom)
        {
            ScrollToBottom(animated: true, force: true);
        }
    }

    private void AttachTrackedMessage(AIChatMessageViewModel message)
    {
        DetachTrackedMessage();
        _trackedMessage = message;
        _trackedMessage.PropertyChanged += OnTrackedMessagePropertyChanged;
    }

    private void DetachTrackedMessage()
    {
        if (_trackedMessage is not null)
        {
            _trackedMessage.PropertyChanged -= OnTrackedMessagePropertyChanged;
            _trackedMessage = null;
        }
    }

    private void OnTrackedMessagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isPinnedToBottom)
        {
            return;
        }

        if (e.PropertyName is nameof(AIChatMessageViewModel.Text)
            or nameof(AIChatMessageViewModel.HasVacancies)
            or nameof(AIChatMessageViewModel.HasRelevance))
        {
            ScrollToBottom(animated: false, force: false);
        }
        else if (e.PropertyName == nameof(AIChatMessageViewModel.IsStreaming) && sender is AIChatMessageViewModel { IsStreaming: false })
        {
            ScrollToBottom(animated: false, force: true);
        }
    }

    private void OnMessagesScrolled(object? sender, ScrolledEventArgs e)
    {
        double maxScrollY = Math.Max(0, MessagesScroll.ContentSize.Height - MessagesScroll.Height);
        _isPinnedToBottom = (maxScrollY - e.ScrollY) <= PinToBottomThreshold;
    }

    private void ScrollToBottom(bool animated, bool force)
    {
        DateTime now = DateTime.UtcNow;
        if (!force && (_scrollDispatchPending || (now - _lastAutoScrollUtc) < StreamScrollThrottle))
        {
            return;
        }

        _lastAutoScrollUtc = now;
        _scrollDispatchPending = true;
        Dispatcher.Dispatch(async () =>
        {
            try
            {
                if (!_isPinnedToBottom)
                {
                    return;
                }

                double targetY = Math.Max(0, MessagesScroll.ContentSize.Height - MessagesScroll.Height);
                await MessagesScroll.ScrollToAsync(0, targetY, animated);
            }
            finally
            {
                _scrollDispatchPending = false;
            }
        });
    }

    public void OnHostDeactivated() => _viewModel.CancelActiveStream();

    /// <summary>
    /// Вихід зі вкладки зупиняє незавершений SSE-потік: відповідь, яку ніхто не бачить, не варто тримати.
    /// </summary>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.CancelActiveStream();
    }
}
