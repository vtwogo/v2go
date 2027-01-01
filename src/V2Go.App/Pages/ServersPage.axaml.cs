using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

/// <summary>A server as shown in the list.</summary>
public sealed record ServerRow(ServerItem Item);

public sealed partial class ServersPage : UserControl
{
    public static readonly IValueConverter Is = new FuncValueConverter<string, string, bool>((value, wanted) => value == wanted);

    readonly AppController _controller = App.Controller;
    /// <summary>Group titles (<see cref="ServerGroup"/>) and <see cref="ServerRow"/>s, in the order shown.</summary>
    readonly AvaloniaList<object> _rows = [];
    bool _filling;

    public ServersPage()
    {
        InitializeComponent();
        CodeItem.IsVisible = ShortCode.Exists;
        ScanItem.IsVisible = Platform.HasCamera;
        WarpItem.IsVisible = EmptyWarp.IsVisible = !OperatingSystem.IsIOS(); // no VPN there yet
        List.ItemsSource = _rows;
        if (!Look.Tv) return;
        Body.MaxWidth = 640;
        // Nothing is copied or photographed on a television: a config comes from a phone, as a code of eight letters.
        (CodeButton.IsVisible, PasteButton.IsVisible, CodeItem.IsVisible, PictureItem.IsVisible) = (ShortCode.Exists, !ShortCode.Exists, false, false);
        if (ShortCode.Exists) EmptyText.Text = Strings.Get("emptyTv");
        // A title without a menu is only read
        List.ContainerPrepared += (_, e) => e.Container.Focusable = _rows[e.Index] is not ServerGroup { IsSubscription: false };
        foreach (var c in (Control[])[Grouped, Fastest]) XYFocus.SetUp(c, First);
        AddHandler(KeyDownEvent, OnRemote, RoutingStrategies.Tunnel);
    }

    /// <summary>The remote control goes from a row to its menu and back, and over the top of the list to what is above it.</summary>
    void OnRemote(object? sender, KeyEventArgs e)
    {
        var (forward, back) = Strings.Direction == FlowDirection.RightToLeft ? (Key.Left, Key.Right) : (Key.Right, Key.Left);
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true) is not { } row) return;
        Control? next = null;
        if (e.Source == row && e.Key == forward) next = Menu(row);
        else if (e.Source is Button && e.Key == back) next = row;
        else if (e.Source is Button && e.Key is Key.Up or Key.Down) { row.Focus(NavigationMethod.Directional); return; } // the list goes on from the row
        else if (e.Source == row && e.Key == Key.Up && !_rows.Take(List.IndexFromContainer(row)).Any(r => r is ServerRow or ServerGroup { IsSubscription: true }))
            next = Search.IsVisible ? Search : Views.IsVisible ? Grouped.IsChecked == true ? Grouped : Fastest : First;
        else if (e.Source == row && e.Key is Key.Space or Key.Enter && row.DataContext is ServerGroup && Menu(row) is { } menu) { e.Handled = true; menu.Flyout?.ShowAt(menu); return; }
        else if (e.Key != forward && e.Key != back) return;
        e.Handled = true;
        next?.Focus(NavigationMethod.Directional);
    }

    static Button? Menu(Control row) => row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name is "More" or "RowMore" && b.IsVisible);

    /// <summary>Where the remote control starts.</summary>
    public Control First => CodeButton.IsVisible ? CodeButton : PasteButton;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _controller.Servers.CollectionChanged += OnListChanged;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _controller.Servers.CollectionChanged -= OnListChanged;
        base.OnDetachedFromVisualTree(e);
    }

    // The controller refills its list one by one; show the result once.
    void OnListChanged(object? sender, EventArgs e)
    {
        if (_filling) return;
        _filling = true;
        Dispatcher.UIThread.Post(() => { _filling = false; Fill(); });
    }

    void Fill()
    {
        var count = _controller.Servers.Count;
        var waiting = _controller.Groups.Where(g => g.IsWaiting).ToList();
        Empty.IsVisible = count == 0 && waiting.Count == 0;
        Views.IsVisible = count > 1;
        Search.IsVisible = count > 8 || !string.IsNullOrEmpty(Search.Text); // short lists do not need it
        var shown = Shown().ToList();
        List<object> rows = [];
        rows.AddRange(waiting);
        if (Fastest.IsChecked == true) rows.AddRange(shown.OrderBy(Rank).Select(s => new ServerRow(s)));
        else
            foreach (var group in shown.GroupBy(s => s.Group))
            {
                rows.Add(group.Key);
                rows.AddRange(group.Select(s => new ServerRow(s)));
            }
        if (rows.SequenceEqual(_rows)) return;
        _rows.Clear();
        _rows.AddRange(rows);
    }

    IEnumerable<ServerItem> Shown()
    {
        var text = Search.Text ?? "";
        return _controller.Servers.Where(i => i.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || i.Server.Address.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    static int Rank(ServerItem s) => !s.IsSupported ? int.MaxValue : s.Failed ? int.MaxValue - 1 : s.Latency ?? int.MaxValue - 2;

    async void ChangeView(object? sender, RoutedEventArgs e)
    {
        Fill();
        if (Fastest.IsChecked == true && !_controller.Servers.Any(s => s.Latency is not null)) await PingAsync(_controller.Servers);
    }

    async Task PingAsync(IEnumerable<ServerItem> items)
    {
        await _controller.PingAsync(items.ToList());
        if (Fastest.IsChecked == true) Fill();
    }

    void Filter(object? sender, TextChangedEventArgs e) => Fill();

    static ServerItem Item(object? sender) => ((ServerRow)((Control)sender!).DataContext!).Item;
    static ServerGroup Group(object? sender) => (ServerGroup)((Control)sender!).DataContext!;
    static MainView Window => App.Current.View!;

    // ---- Adding ----

    public void PasteNow() => Paste(null, new());

    async void Paste(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var text = Platform.CopiedText() ?? await clipboard.TryGetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) { using var image = await clipboard.TryGetBitmapAsync(); text = image is null ? null : QrCode.Read(image); }
        await ImportAsync(text);
    }

    async Task ImportAsync(string? text)
    {
        if (ShortCode.Exists && ShortCode.Clean(text) is { } code)
        {
            if (await _controller.ImportCodeAsync(code) is { } trouble) await Window.AskAsync(Strings.Get("enterCode"), Strings.Get(trouble), null);
            else ShowNewest();
            return;
        }
        if (string.IsNullOrWhiteSpace(text) || !await _controller.ImportAsync(text)) await Window.AskAsync(Strings.Get("paste"), Strings.Get(ShareLink.IsNpv(text) ? "npvLocked" : ShareLink.IsLockedSlipNet(text) ? "whyLocked" : "nothingFound"), null);
        else ShowNewest();
    }

    /// <summary>Back to the top of the whole list, where the configs added last are.</summary>
    void ShowNewest()
    {
        Grouped.IsChecked = true;
        Search.Text = "";
        Fill();
        Dispatcher.UIThread.Post(() => { if (_rows.Count > 0) List.ScrollIntoView(0); }, DispatcherPriority.Background);
    }

    async void AddSubscription(object? sender, RoutedEventArgs e)
    {
        var form = new SubscriptionForm();
        if (!await Window.AskAsync(Strings.Get("addSubscription"), form, Strings.Get("add"))) return;
        var url = form.Url.Text?.Trim() ?? "";
        if (SubscriptionService.IsSubscriptionUrl(url)) { await _controller.AddSubscriptionAsync(form.NameBox.Text?.Trim() ?? "", url); ShowNewest(); }
        else await ImportAsync(url);
    }

    public void GetWarpNow() => GetWarp(null, new());

    /// <summary>A free config from Cloudflare, or a better address for the one from before.</summary>
    async void GetWarp(object? sender, RoutedEventArgs e)
    {
        if (_controller.OwnWarp is null)
        {
            var terms = new Button { Name = "WarpTerms", Classes = { "round", "plain" }, Content = Strings.Get("warpTerms"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 12, 0, 0) };
            terms.Click += (_, _) => { if (!Platform.Open(Warp.Terms)) terms.Content = new TextBlock { Text = Warp.Terms, FlowDirection = FlowDirection.LeftToRight, TextWrapping = TextWrapping.Wrap }; };
            var about = new StackPanel { Children = { new TextBlock { Name = "WarpAbout", Text = Strings.Get("warpAbout"), FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap }, terms } };
            if (!await Window.AskAsync(Strings.Get("freeWarp"), about, Strings.Get("warpAgree"))) return;
        }
        var status = new TextBlock { Name = "WarpStatus", Text = Strings.Get(_controller.OwnWarp is null ? "warpMaking" : "warpFinding"), FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap };
        var spin = new Avalonia.Controls.Shapes.Arc { Classes = { "spin" }, HorizontalAlignment = HorizontalAlignment.Left };
        var connect = new Button { Name = "WarpConnect", Classes = { "round", "main" }, Content = Strings.Get("connect"), HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        connect.Click += async (_, _) =>
        {
            Window.CloseDrawer();
            if (_controller.Servers.FirstOrDefault(s => s.Server.Id == _controller.OwnWarp?.Id) is { IsActive: false } own) await _controller.ToggleAsync(own);
        };
        var drawer = new StackPanel { Spacing = 14, Children = { new TextBlock { Classes = { "title" }, FontSize = 20, Text = Strings.Get("freeWarp") }, status, spin, connect } };
        Window.ShowDrawer(drawer);
        var trouble = await _controller.GetWarpAsync(key => status.Text = Strings.Get(key));
        spin.IsVisible = false;
        status.Text = Strings.Get(trouble ?? "warpReady");
        connect.IsVisible = trouble is null && _controller.Servers.FirstOrDefault(s => s.Server.Id == _controller.OwnWarp?.Id) is { IsActive: false };
        if (Look.Tv && connect.IsVisible && connect.IsAttachedToVisualTree()) Dispatcher.UIThread.Post(() => connect.Focus(NavigationMethod.Directional));
        if (_controller.OwnWarp is not null) ShowNewest();
    }

    async void EnterCode(object? sender, RoutedEventArgs e)
    {
        var box = new TextBox { Name = "CodeBox", Classes = { "ltr" }, PlaceholderText = "ABCD-2345", FontSize = 22, FontWeight = FontWeight.SemiBold, LetterSpacing = 2, MaxLength = 12, TextAlignment = TextAlignment.Center, MinHeight = 56, VerticalContentAlignment = VerticalAlignment.Center };
        TextInputOptions.SetShowSuggestions(box, false);
        TextInputOptions.SetAutoCapitalization(box, true);
        var before = "";
        box.TextChanged += (_, _) =>
        {
            var (text, caret) = ShortCode.Typed(before, box.Text ?? "", box.CaretIndex);
            before = text;
            if (box.Text != text) (box.Text, box.CaretIndex) = (text, caret);
        };
        var error = new TextBlock { Name = "CodeError", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0), IsVisible = false, [!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Critical") };
        var form = new StackPanel { Children = { new TextBlock { Classes = { "label" }, Text = Strings.Get("codeLabel") }, box, error } };
        form.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => box.Focus());
        while (await Window.AskAsync(Strings.Get("enterCode"), form, Strings.Get("add")))
        {
            var trouble = ShortCode.Clean(box.Text) is { } code ? await _controller.ImportCodeAsync(code) : "codeNotFound";
            if (trouble is null) { ShowNewest(); return; }
            (error.Text, error.IsVisible) = (Strings.Get(trouble), true);
        }
    }

    void AddManual(object? sender, RoutedEventArgs e) => EditServer(new Server { Protocol = ProxyProtocol.Vless }, "addManual");

    async void ScanQr(object? sender, RoutedEventArgs e)
    {
        var (allowed, text) = await Platform.ScanAsync();
        if (!allowed) await Window.AskAsync(Strings.Get("scanQr"), Strings.Get("cameraRefused"), null);
        else if (text is not null) await ImportAsync(text);
    }

    async void AddQrImage(object? sender, RoutedEventArgs e)
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.Count == 0) return;
        string? text = null;
        try { await using var stream = await files[0].OpenReadAsync(); using var image = new Bitmap(stream); text = QrCode.Read(image); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or InvalidOperationException) { }
        await ImportAsync(text);
    }

    // ---- One server ----

    async void RowTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual v || v.FindAncestorOfType<Button>(true) is not null) return; // the row's own button
        if (v.FindAncestorOfType<ListBoxItem>(true)?.DataContext is ServerRow row) await _controller.SelectAsync(row.Item);
    }

    async void RowKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is Button || e.Key is not (Key.Enter or Key.Space) || List.SelectedItem is not ServerRow row) return;
        e.Handled = true;
        if (Look.Tv && row.Item.IsSupported) await _controller.ToggleAsync(row.Item); // OK on the remote control connects at once
        else await _controller.SelectAsync(row.Item);
    }

    async void ToggleRow(object? sender, RoutedEventArgs e) => await _controller.ToggleAsync(Item(sender));
    async void PingOne(object? sender, RoutedEventArgs e) => await PingAsync([Item(sender)]);
    void Edit(object? sender, RoutedEventArgs e) => EditServer(Item(sender).Server, "edit");
    async void Delete(object? sender, RoutedEventArgs e) => await _controller.DeleteAsync(Item(sender));
    void CopyLink(object? sender, RoutedEventArgs e) => Copy(ShareLink.ToLink(Item(sender).Server));

    async void EditServer(Server server, string title)
    {
        var form = new ServerForm(server);
        while (await Window.AskAsync(Strings.Get(title), form, Strings.Get("save")))
        {
            if (form.Result() is { } result) { await _controller.SaveServerAsync(result); if (title != "edit") ShowNewest(); return; }
            form.ShowError();
        }
    }

    async void ShowQr(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        var image = new Image { Source = QrCode.Create(ShareLink.ToLink(item.Server)), Width = 280, Height = 280, FlowDirection = FlowDirection.LeftToRight };
        await Window.AskAsync(item.Name, new Border { Background = Brushes.White, CornerRadius = new(8), Child = image, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center }, null);
    }

    /// <summary>The config as a code of eight letters. If the server for those can't be reached, as a long one, which needs none.</summary>
    async void ShowCode(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        var code = new SelectableTextBlock { Name = "Code", FlowDirection = FlowDirection.LeftToRight, TextWrapping = TextWrapping.Wrap, MaxHeight = 200 };
        var hint = new TextBlock { Name = "CodeHint", Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        var copy = new Button { Name = "CopyCode", Classes = { "round", "main" }, Content = Strings.Get("copyCode"), HorizontalAlignment = HorizontalAlignment.Stretch };
        copy.Click += (_, _) => { Copy(code.Text!); copy.Content = Strings.Get("copied"); };
        if (ShortCode.Exists) (code.Text, code.FontSize, code.TextAlignment, copy.IsEnabled, hint.Text) = (Strings.Get("codeMaking"), 15, TextAlignment.Center, false, Strings.Get("shareShortHint"));
        else ShowLong();
        Window.ShowDrawer(new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Classes = { "title" }, FontSize = 20, Text = Strings.Get("shareCode") },
                new TextBlock { Classes = { "secondary" }, FontSize = 14, Text = item.Name },
                new Border { Classes = { "card" }, CornerRadius = new(16), Padding = new(16, 14), MinHeight = 72, Child = code },
                copy,
                hint,
            },
        });
        code.VerticalAlignment = VerticalAlignment.Center;
        if (!ShortCode.Exists) return;
        if (await _controller.ShortCodeAsync(item.Server) is { } eight) (code.Text, code.FontSize, code.FontWeight, code.LetterSpacing) = (eight, 32, FontWeight.SemiBold, 2);
        else ShowLong();
        copy.IsEnabled = true;

        void ShowLong() => (code.Text, code.FontSize, code.LineHeight, code.TextAlignment, hint.Text) = (ShareCode.Create(item.Server), 13, 20, TextAlignment.Left, Strings.Get("shareCodeHint"));
    }

    async void Copy(string text) { if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text); }

    // ---- Groups ----

    async void PingAll(object? sender, RoutedEventArgs e) => await PingAsync(Shown());
    async void UpdateAll(object? sender, RoutedEventArgs e) => await _controller.UpdateAllAsync();
    async void UpdateGroup(object? sender, RoutedEventArgs e) => await _controller.UpdateAsync(Group(sender).Subscription!);

    async void EditGroup(object? sender, RoutedEventArgs e)
    {
        var sub = Group(sender).Subscription!;
        var form = new SubscriptionForm(sub);
        while (await Window.AskAsync(Strings.Get("editSubscription"), form, Strings.Get("save")))
        {
            var url = form.Url.Text?.Trim() ?? "";
            if (SubscriptionService.IsSubscriptionUrl(url)) { await _controller.EditSubscriptionAsync(sub, form.NameBox.Text?.Trim() ?? "", url); return; }
            form.Error.IsVisible = true;
        }
    }

    async void PingGroup(object? sender, RoutedEventArgs e) { var g = Group(sender); await PingAsync(_controller.Servers.Where(s => s.Group == g)); }
    void CopyGroupLink(object? sender, RoutedEventArgs e) => Copy(Group(sender).Subscription!.Url);

    async void DeleteGroup(object? sender, RoutedEventArgs e)
    {
        var sub = Group(sender).Subscription!;
        if (await Window.AskAsync(Strings.Get("delete"), Strings.Get("deleteGroupAsk", sub.Name), Strings.Get("delete"), danger: true)) await _controller.DeleteSubscriptionAsync(sub);
    }
}
