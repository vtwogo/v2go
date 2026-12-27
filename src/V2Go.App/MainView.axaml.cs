using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using V2Go.App.Pages;
using V2Go.App.Services;

namespace V2Go.App;

/// <summary>The whole app, with the pages above a tab bar: the content of the window, or of the screen on a phone.</summary>
public sealed partial class MainView : UserControl
{
    static readonly Type[] PageTypes = [typeof(HomePage), typeof(ServersPage), typeof(SettingsPage)];
    readonly DispatcherTimer _toastTimer = new();
    TaskCompletionSource<bool>? _answer;
    SettingsPage? _behind;
    TopLevel? _top;
    int _tab = -1;
    Action? _toastUse;
    readonly Slide _drawer, _sheet;

    public MainView()
    {
        InitializeComponent();
        Root.FlowDirection = Strings.Direction;
        if (Look.Motion)
        {
            Nav.Classes.Add("moves");
            Light.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromSeconds(0.42), Easing = new SplineEasing(0.22, 1, 0.36, 1) }];
        }
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); MoveToast(false); };
        App.Controller.Notified += Toast;
        App.Controller.Shared += OnShared;
        _drawer = new(this, Drawer, DrawerShade, DrawerBox, Grip, 480, CloseDrawer, () => DrawerContent.Content = null);
        _sheet = new(this, Sheet, SheetShade, SheetBox, SheetGrip, 372, () => _answer?.TrySetResult(false), () => SheetContent.Content = null);
        _drawer.Start();
        _sheet.Start();
        SheetOk.Click += (_, _) => _answer?.TrySetResult(true);
        SheetCancel.Click += (_, _) => _answer?.TrySetResult(false);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        if (Look.Tv) ShapeForTv();
        if (App.Controller.IsFirstRun) { Bar.IsVisible = Fade.IsVisible = false; Show(new WelcomePage(), true); }
        else Open(typeof(HomePage));
        if (Look.Opening && Look.Motion)
        {
            _splash = new((Page as HomePage)?.Map, () => { if (_splash is { } s) Dispatcher.UIThread.Post(() => Root.Children.Remove(s)); _splash = null; if (Look.Tv && Page is { } page) FocusPage(page); });
            Avalonia.Controls.Grid.SetRowSpan(_splash, 2);
            Root.Children.Add(_splash);
            _splash.Margin = Glow.Margin;
        }
        Look.Opening = false;
    }

    /// <summary>The opening, while it runs.</summary>
    Splash? _splash;

    // ---- Television ----

    bool _inTabs;

    /// <summary>The tabs go to the top, clear of the edges that some televisions cut off, and the page below them.</summary>
    void ShapeForTv()
    {
        (Bar.VerticalAlignment, Bar.Width, Bar.Height, Bar.Margin) = (Avalonia.Layout.VerticalAlignment.Top, 450, 50, new(0, 20, 0, 0));
        Avalonia.Controls.Grid.SetRow(Bar, 0);
        Avalonia.Controls.Grid.SetRowSpan(Bar, 2);
        (Fade.IsVisible, Caption.IsVisible) = (false, false);
        Host.Margin = new(24, App.Controller.IsFirstRun ? 0 : 36, 24, 0);
        AddHandler(GotFocusEvent, OnTvFocus, RoutingStrategies.Bubble, true);
    }

    /// <summary>The remote control opens a tab by moving to it. Coming up from the page it always arrives at the open one.</summary>
    void OnTvFocus(object? sender, RoutedEventArgs e)
    {
        var was = _inTabs;
        _inTabs = e.Source is RadioButton tab && Nav.Children.Contains(tab);
        if (!_inTabs) return;
        if (!was && _tab >= 0) Nav.Children[_tab].Focus(NavigationMethod.Directional);
        else ((RadioButton)e.Source!).IsChecked = true;
    }

    /// <summary>Puts the remote control on the page's main button, unless it is on the tabs.</summary>
    void FocusPage(Control page) => Dispatcher.UIThread.Post(() =>
    {
        if (_splash is not null || Page != page || _inTabs || Sheet.IsHitTestVisible && Sheet.IsVisible) return;
        var first = page switch { HomePage home => home.Connect, WelcomePage welcome => welcome.First, ServersPage servers => servers.First, _ => page.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible && c is not ScrollViewer) };
        first?.Focus(NavigationMethod.Directional);
    }, DispatcherPriority.Loaded);

    /// <summary>In the settings up and down go through every row. By place alone, controls at the other edge would be passed over.</summary>
    bool StepInSettings(KeyEventArgs e)
    {
        if (Page is not SettingsPage page || e.Source is not Control here || here is ComboBox { IsDropDownOpen: true } || !page.IsVisualAncestorOf(here)) return false;
        var stops = page.GetVisualDescendants().OfType<Control>().Where(c => c.Focusable && c.TemplatedParent is null && c is not ScrollViewer && c.IsEffectivelyVisible && c.IsEffectivelyEnabled).ToList();
        var next = stops.IndexOf(here) + (e.Key == Key.Down ? 1 : -1);
        return next >= 0 && (next == stops.Count || stops[next].Focus(NavigationMethod.Directional)); // above the first are the tabs
    }

    /// <summary>While something lies over the page, the remote control must not wander off behind it.</summary>
    void Behind(bool reachable) { if (Look.Tv) Host.IsEnabled = Bar.IsEnabled = reachable; }

    /// <summary>To be called when it is no longer used.</summary>
    public void End() { App.Controller.Notified -= Toast; App.Controller.Shared -= OnShared; _toastTimer.Stop(); _answer?.TrySetResult(false); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top is null) return;
        _top.BackRequested += OnBack;
        if (_top.InputPane is { } keyboard) keyboard.StateChanged += OnKeyboard;
        if (OperatingSystem.IsIOS() && _top.InsetsManager is { } insets) { insets.SafeAreaChanged += OnEdges; Fit(insets.SafeAreaPadding); }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top is not null) _top.BackRequested -= OnBack;
        if (_top?.InputPane is { } keyboard) keyboard.StateChanged -= OnKeyboard;
        if (_top?.InsetsManager is { } insets) insets.SafeAreaChanged -= OnEdges;
        _top = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>The back gesture of a phone: closes the question, leaves the logs, goes to the first page, and only then leaves the app.</summary>
    void OnBack(object? sender, RoutedEventArgs e)
    {
        if (_answer is not null) _answer.TrySetResult(false);
        else if (Drawer.IsVisible) CloseDrawer();
        else if (_behind is not null) Back();
        else if (_tab > 0) Open(typeof(HomePage));
        else return;
        e.Handled = true;
    }

    /// <summary>Keeps forms above the keyboard of a phone.</summary>
    void OnKeyboard(object? sender, InputPaneStateEventArgs e)
    {
        if (OperatingSystem.IsAndroid() && !OperatingSystem.IsAndroidVersionAtLeast(30)) return; // the screen itself gets smaller, see MainActivity
        var covered = _top is not null && e.NewState == InputPaneState.Open ? Math.Max(0, _top.ClientSize.Height - e.EndRect.Top) : 0;
        // Behind the keyboard the home bar needs no room of its own.
        Sheet.Margin = new(-_edges.Left, -_edges.Top, -_edges.Right, covered - _edges.Bottom);
        _sheet.Edges = covered > 0 ? new(0, _edges.Top, 0, 0) : _edges;
        if (!Look.Tv) Host.Margin = new(0, 0, 0, Math.Max(0, covered - _edges.Bottom));
    }

    // ---- iPhone ----

    /// <summary>What the clock and the home bar take from the screen.</summary>
    Thickness _edges;

    void OnEdges(object? sender, SafeAreaChangedArgs e) => Fit(e.SafeAreaPadding);

    /// <summary>The backdrop reaches the edges of the screen, and what can be read or touched stays clear of the clock and the home bar.</summary>
    void Fit(Thickness edges)
    {
        _edges = edges;
        Root.Margin = edges;
        Glow.Margin = Drawer.Margin = Sheet.Margin = new(-edges.Left, -edges.Top, -edges.Right, -edges.Bottom);
        if (_splash is not null) _splash.Margin = Glow.Margin;
        _drawer.Edges = _sheet.Edges = edges;
        Fade.Margin = new(-edges.Left, 0, -edges.Right, -edges.Bottom);
        Fade.Height = 112 + edges.Bottom;
        if (!Look.Tv) Bar.Margin = new(0, 0, 0, edges.Bottom > 0 ? 0 : 16);
    }

    public Control? Page => Host.Content as Control;

    /// <summary>Shows a tab, or the logs, which belong to the settings.</summary>
    public void Open(Type page)
    {
        if (Page is WelcomePage) return; // the language comes first
        var tab = (RadioButton)Nav.Children[Array.IndexOf(PageTypes, page == typeof(LogsPage) ? typeof(SettingsPage) : page)];
        if (tab.IsChecked != true) tab.IsChecked = true;
        else if (page != typeof(LogsPage)) Back();
        if (page == typeof(LogsPage) && Page is SettingsPage settings) { _behind = settings; Show(new LogsPage(), true); }
    }

    /// <summary>Leaves the logs for the settings, as they were.</summary>
    public void Back()
    {
        if (_behind is null) return;
        Show(_behind, false);
        _behind = null;
    }

    void NavChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } tab) return;
        var index = Nav.Children.IndexOf(tab);
        if (index == _tab) return;
        var forward = index > _tab;
        (_tab, _behind) = (index, null);
        var width = (Bar.Width - Bar.Padding.Left - Bar.Padding.Right - Bar.BorderThickness.Left - Bar.BorderThickness.Right) / PageTypes.Length;
        Light.RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"translateX({index * width}px)"));
        Show((Control)Activator.CreateInstance(PageTypes[index])!, forward);
    }

    void NavClicked(object? sender, RoutedEventArgs e) { if (Nav.Children.IndexOf((e.Source as Control)!) == Array.IndexOf(PageTypes, typeof(SettingsPage))) Back(); }

    /// <summary>The old page goes at once, as pages are see-through and would show through each other; the new one slides in a little from its side.</summary>
    void Show(Control page, bool forward)
    {
        page.Opacity = 0;
        Host.Content = page;
        _ = new Animation
        {
            Duration = TimeSpan.FromSeconds(0.18), Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new(0), Setters = { new Setter(TranslateTransform.XProperty, !Look.Motion ? 0d : forward ? 28d : -28d), new Setter(OpacityProperty, 0d) } },
                new KeyFrame { Cue = new(1), Setters = { new Setter(TranslateTransform.XProperty, 0d), new Setter(OpacityProperty, 1d) } },
            },
        }.RunAsync(page);
        page.Opacity = 1; // counts once the animation has ended
        if (Look.Tv) FocusPage(page);
    }

    void Drag(object? sender, PointerPressedEventArgs e) { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) (_top as Window)?.BeginMoveDrag(e); }
    void Zoom(object? sender, TappedEventArgs e) { if (_top is Window w) w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }

    void OnKey(object? sender, KeyEventArgs e)
    {
        var command = e.KeyModifiers == Platform.Command;
        if (_answer is not null)
        {
            if (e.Key == Key.Escape) { e.Handled = true; _answer.TrySetResult(false); }
            else if (e.Key == Key.Enter && e.Source is not Button and not ComboBox) { e.Handled = true; _answer.TrySetResult(SheetOk.IsVisible); }
        }
        else if (Look.Tv && e.Key is (Key.Up or Key.Down) && !_inTabs && !Drawer.IsVisible && StepInSettings(e)) e.Handled = true;
        else if (Look.Tv && e.Key == Key.Down && _inTabs && Page is { } page) { e.Handled = true; _inTabs = false; FocusPage(page); }
        else if (e.Key == Key.Escape && Drawer.IsVisible) { e.Handled = true; CloseDrawer(); }
        else if (e.Key == Key.Escape && _behind is not null) { e.Handled = true; Back(); }
        else if (command && e.Key == Key.W) { e.Handled = true; (_top as Window)?.Close(); }
        else if (command && e.Key is >= Key.D1 and <= Key.D3) { e.Handled = true; Open(PageTypes[e.Key - Key.D1]); }
        else if (command && e.Key == Key.V && e.Source is not TextBox && Page is ServersPage servers) { e.Handled = true; servers.PasteNow(); }
    }

    /// <summary>Shows a question or form over the page; returns true if the main button was used. On a phone and in a narrow window it comes from the bottom.</summary>
    public async Task<bool> AskAsync(string title, object content, string? action, bool danger = false)
    {
        if (_answer is not null) return false;
        SheetTitle.Text = title;
        SheetContent.Content = content as Control ?? new TextBlock { Text = content.ToString(), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        SheetOk.IsVisible = action is not null;
        SheetOk.Content = action;
        SheetOk.Classes.Set("main", !danger);
        SheetOk.Classes.Set("danger", danger);
        SheetCancel.Content = Strings.Get(action is null ? "close" : "cancel");
        SheetScroll.Offset = default;
        _sheet.Open();
        var before = _top?.FocusManager?.GetFocusedElement();
        Behind(false);
        (action is null ? SheetCancel : SheetOk).Focus(Look.Tv ? NavigationMethod.Directional : NavigationMethod.Unspecified);
        _answer = new();
        try { return await _answer.Task; }
        finally
        {
            _answer = null;
            _sheet.Close(); // turns around if the form is shown again after an error
            Behind(!Drawer.IsHitTestVisible || !Drawer.IsVisible);
            before?.Focus(Look.Tv ? NavigationMethod.Directional : NavigationMethod.Unspecified);
        }
    }

    // A notice can't be pressed with a remote control, so there the guide opens by itself.
    void OnShared() { if (Look.Tv) ShowDrawer(new ShareGuide()); else ShowShared(); }
    void ShowShared() => Toast(Strings.Get("shareOn"), Strings.Get("shareOnHint"), false, () => ShowDrawer(new ShareGuide()));

    // ---- The drawer ----

    /// <summary>Slides something up from the bottom. It goes away with its button, a tap beside it, Escape, or by pulling it down.</summary>
    public void ShowDrawer(Control content)
    {
        DrawerContent.Content = content;
        DrawerScroll.Offset = default;
        _drawer.Open();
        _before = _top?.FocusManager?.GetFocusedElement();
        Behind(false);
        DrawerClose.Focus(Look.Tv ? NavigationMethod.Directional : NavigationMethod.Unspecified);
    }

    IInputElement? _before;

    public void CloseDrawer()
    {
        _drawer.Close();
        if (!Look.Tv) return;
        Behind(true);
        _before?.Focus(NavigationMethod.Directional);
    }

    void ShadeTapped(object? sender, TappedEventArgs e) => CloseDrawer();
    void CloseClicked(object? sender, RoutedEventArgs e) => CloseDrawer();

    // ---- Notices ----

    void ToastTapped(object? sender, TappedEventArgs e)
    {
        var use = _toastUse;
        _toastTimer.Stop();
        MoveToast(false);
        use?.Invoke();
    }

    public void Toast(string title, string message, bool error) => Toast(title, message, error, null);

    /// <param name="use">What a tap on it does.</param>
    void Toast(string title, string message, bool error, Action? use)
    {
        _toastUse = use;
        ToastMore.IsVisible = use is not null;
        ToastBox.Cursor = use is null ? null : new Cursor(StandardCursorType.Hand);
        ToastTitle.Text = title;
        ToastMessage.Text = message;
        ToastMessage.IsVisible = message != "";
        ToastIcon.Data = (Geometry)this.FindResource(error ? "ErrorCircleFilled" : "CheckmarkCircleFilled")!;
        ToastIcon[!ForegroundProperty] = new DynamicResourceExtension(error ? "Critical" : "Success");
        MoveToast(true);
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(error || use is not null ? 7 : 3);
        _toastTimer.Start();
    }

    void MoveToast(bool show)
    {
        ToastBox.Opacity = show ? 1 : 0;
        ToastBox.IsHitTestVisible = show && _toastUse is not null;
        ToastBox.RenderTransform = TransformOperations.Parse(show || !Look.Motion ? "translateY(0px)" : "translateY(-24px)");
    }
}
