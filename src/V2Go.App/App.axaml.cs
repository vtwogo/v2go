using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using V2Go.App.Pages;
using V2Go.App.Services;

namespace V2Go.App;

public sealed class App : Application
{
    TrayIcon? _tray;
    NativeMenuItem? _toggle;
    readonly List<(NativeMenuItem Item, string Key)> _menuItems = [];
    bool _quitting;
    WindowIcon? _trayOn, _trayOff;
    /// <summary>Where the app is shown on a phone, which has no windows.</summary>
    ContentControl? _screen;
    static WindowIcon Icon(string state) => new(AssetLoader.Open(new Uri($"avares://v2go/Assets/tray-{state}.ico")));

    public static AppController Controller { get; private set; } = null!;
    public static new App Current => (App)Application.Current!;
    public MainWindow? MainWindow { get; private set; }
    public MainView? View => MainWindow?.View ?? _screen?.Content as MainView;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if ANDROID || IOS
        Styles.Add(TouchRows());
#endif
        if (Look.Tv) UseTv();
    }

    public void UseTv() => Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null) { Source = new("avares://v2go/Themes/Tv.axaml") });

    /// <summary>Fingers need slightly larger rows in menus than a mouse.</summary>
    public static Style TouchRows() => new(x => Selectors.Or(x.OfType<MenuItem>(), x.OfType<ComboBoxItem>())) { Setters = { new Setter(Layoutable.MinHeightProperty, 36d), new Setter(TemplatedControl.FontSizeProperty, 14d) } };

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is IActivityApplicationLifetime phone)
        {
            Start(Platform.DataDirectory);
            // The screen can be closed and opened again while the connection goes on.
            phone.MainViewFactory = () =>
            {
                View?.End();
                var first = _screen is null;
                _screen = new() { Content = new MainView() };
                if (first && Controller.Settings.ConnectOnLaunch && Controller.Selected is not null) Ui.Post(() => _ = Controller.ConnectAsync());
                return _screen;
            };
            return;
        }
        if (ApplicationLifetime is ISingleViewApplicationLifetime single) // iPhone
        {
            Start(Platform.DataDirectory);
            _screen = new() { Content = new MainView() };
            TopLevel.SetAutoSafeAreaPadding(_screen, false); // see MainView.Fit
            single.MainView = _screen;
            return;
        }
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return; // the smoke test starts it by itself
        Dispatcher.UIThread.UnhandledException += (_, _) => Controller?.RestoreProxy();
        Start(Platform.DataDirectory);
#if !ANDROID && !IOS
        try { Startup.TakeOver(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // only a convenience
#endif
        // An error is not lost while the window is closed.
        Controller.Notified += (title, message, error) => { if (error && MainWindow is null && !_quitting) { ShowWindow(); View!.Toast(title, message, true); } };
        BuildMenus();
        Controller.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(AppController.State) or nameof(AppController.Selected)) RefreshTray(); };
        // Cmd+Q, the Dock and logging out: put the proxy back at once; the core ends with the app.
        desktop.ShutdownRequested += (_, _) => { _quitting = true; Controller.RestoreProxy(); };
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowWindow(); }; // a click on the Dock icon
        if (desktop.Args?.Contains("--minimized") != true) ShowWindow();
        if (Controller.Settings.ConnectOnLaunch && Controller.Selected is not null) _ = Controller.ConnectAsync();
    }

    public static void Start(string dataDirectory) => Controller = new AppController(dataDirectory);

    public void ShowWindow()
    {
        if (MainWindow is null)
        {
            MainWindow = new MainWindow();
            // Closing the window leaves the app running in the menu bar.
            MainWindow.Closed += (s, _) => { if (MainWindow == s) MainWindow = null; };
        }
        MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    /// <summary>Rebuilds the window in the chosen language, on the settings page unless another is given.</summary>
    public void RebuildWindow(Type? page = null)
    {
        Controller.Relocalize();
        foreach (var (item, key) in _menuItems) item.Header = Strings.Get(key);
        if (_tray is not null) RefreshTray();
        if (_screen is not null)
        {
            View?.End();
            _screen.Content = new MainView();
            View!.Open(page ?? typeof(SettingsPage));
            return;
        }
        var old = MainWindow!;
        MainWindow = null;
        ShowWindow();
        MainWindow!.Position = old.Position;
        MainWindow.Width = old.Width; MainWindow.Height = old.Height;
        View!.Open(page ?? typeof(SettingsPage));
        old.Close();
    }

    public async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        MainWindow?.Hide();
        await Controller.DisconnectAsync();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    /// <summary>The menus are made once: a native menu can't be exchanged for another one, so a new language only changes the texts.</summary>
    void BuildMenus()
    {
        NativeMenuItem Item(string key, Action action, KeyGesture? gesture = null)
        {
            var item = new NativeMenuItem(Strings.Get(key)) { Gesture = gesture };
            item.Click += (_, _) => action();
            _menuItems.Add((item, key));
            return item;
        }
        NativeMenu.SetMenu(this, new NativeMenu { Items = { Item("open", ShowWindow), new NativeMenuItemSeparator(), Item("exit", Quit, new KeyGesture(Key.Q, Platform.Command)) } });
        (_trayOn, _trayOff) = (Icon("on"), Icon("off"));
        _toggle = new NativeMenuItem();
        _toggle.Click += (_, _) => _ = Controller.ToggleAsync();
        _tray = new TrayIcon { Menu = new NativeMenu { Items = { _toggle, Item("open", ShowWindow), new NativeMenuItemSeparator(), Item("exit", Quit) } } };
        _tray.Clicked += (_, _) => ShowWindow(); // on macOS a click opens the menu instead
        RefreshTray();
        TrayIcon.SetIcons(this, [_tray]);
    }

    void RefreshTray()
    {
        _tray!.Icon = Controller.IsConnected ? _trayOn : _trayOff;
        _tray.ToolTipText = Controller.IsConnected ? $"v2go · {Controller.Selected?.Name}" : "v2go";
        _toggle!.Header = Strings.Get(Controller.State == ConnectionState.Disconnected ? "connect" : "disconnect");
    }
}
