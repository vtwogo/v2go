using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using V2Go.App.Services;

namespace V2Go.App.Pages;

public sealed partial class LogsPage : UserControl
{
    readonly AppController _controller = App.Controller;

    public LogsPage()
    {
        InitializeComponent();
        List.ItemsSource = _controller.Logs;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _controller.Logs.CollectionChanged += OnChanged;
        Update(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _controller.Logs.CollectionChanged -= OnChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnChanged(object? sender, EventArgs e) => Update(false);

    void Update(bool force)
    {
        Empty.IsVisible = _controller.Logs.Count == 0;
        // Follow new lines only while the user is at the end, so reading back is not interrupted.
        if (_controller.Logs.Count > 0 && (force || List.Scroll is not { } s || s.Offset.Y >= s.Extent.Height - s.Viewport.Height - 40))
            Dispatcher.UIThread.Post(() => { if (_controller.Logs.Count > 0) List.ScrollIntoView(_controller.Logs.Count - 1); }, DispatcherPriority.Background);
    }

    void Back(object? sender, RoutedEventArgs e) => App.Current.View?.Back();
    void Clear(object? sender, RoutedEventArgs e) => _controller.Logs.Clear();
    async void CopyAll(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(string.Join('\n', _controller.Logs));
    }
}
