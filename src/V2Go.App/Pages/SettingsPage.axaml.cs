using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

public sealed record LanguageChoice(string Code, string FlagCode, string Name)
{
    public IImage? Flag => Flags.Of(FlagCode);
    public static List<LanguageChoice> All() => [.. Strings.Languages.Select(l => new LanguageChoice(l.Code, l.Flag, l.Name))];
    public override string ToString() => Name; // read by screen readers
}

public sealed record CountryChoice(string Code, string Name)
{
    public IImage? Flag => Code == "" ? null : Flags.Of(Code);
    public override string ToString() => Name; // read by screen readers

    /// <summary>"Off", then the countries by name.</summary>
    public static List<CountryChoice> All()
    {
        var order = CultureInfo.GetCultureInfo(Strings.Language).CompareInfo;
        return [new("", Strings.Get("noCountry")), .. DirectSites.Countries.Select(c => new CountryChoice(c.Code, c.Names[Strings.Language]))
            .OrderBy(c => c.Name, Comparer<string>.Create((a, b) => order.Compare(a, b)))];
    }
}

public sealed partial class SettingsPage : UserControl
{
    public AppController Controller { get; } = App.Controller;
    public AppSettings Settings => Controller.Settings;
    public IReadOnlyList<CountryChoice> Countries { get; } = CountryChoice.All();
    public IReadOnlyList<LanguageChoice> Languages { get; } = LanguageChoice.All();
    string _language = Strings.Language, _saved = "";
    (string?, string?) _shownPorts;
    bool _ready;

    public SettingsPage()
    {
        InitializeComponent();
        DataContext = this;
        if (Look.Tv) Body.MaxWidth = 640;
        LanguageBox.SelectedItem = Languages.First(l => l.Code == Strings.Language);
        CountryBox.SelectedItem = Countries.FirstOrDefault(c => c.Code == Settings.DirectCountry) ?? Countries[0];
        OpenAtLogin.IsChecked = Startup.Enabled;
        ShowPorts();
        CountRow.IsVisible = UsageCount.Exists;
        // A phone always uses the tunnel, and there is nothing else to set.
        if (Platform.TunnelOnly) StartupRow.IsVisible = TunnelRow.IsVisible = ProxyRow.IsVisible = TelegramRow.IsVisible = false;
        About.Hint = Strings.Get("aboutText", typeof(App).Assembly.GetName().Version!.ToString(3));
        // One set of handlers for every control on the page; bindings have already written to Settings by then.
        AddHandler(Button.ClickEvent, OnEdited);
        AddHandler(SelectingItemsControl.SelectionChangedEvent, OnEdited);
        AddHandler(LostFocusEvent, OnEdited);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _saved = Snapshot();
        _ready = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Commit();
        _ready = false;
        base.OnDetachedFromVisualTree(e);
    }

    static string Snapshot() => JsonSerializer.Serialize(App.Controller.Settings);

    // Let the control's own binding finish first.
    void OnEdited(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(Commit, DispatcherPriority.Background);

    void Commit()
    {
        if (!_ready) return;
        if (OpenAtLogin.IsChecked is { } startup && startup != Startup.Enabled) Startup.Enabled = startup;
        ReadPorts();
        if (CountryBox.SelectedItem is CountryChoice country) Settings.DirectCountry = country.Code;
        var newLanguage = LanguageBox.SelectedItem is LanguageChoice l && l.Code != _language;
        if (newLanguage) Settings.Language = _language = ((LanguageChoice)LanguageBox.SelectedItem!).Code;
        // An emptied field gives null.
        Settings.Dns ??= ""; Settings.DirectRules ??= ""; Settings.ProxyRules ??= ""; Settings.BlockRules ??= "";
        var now = Snapshot();
        if (now == _saved) return;
        _saved = now;
        if (!Settings.CountUsage) Controller.Data.Usage = new(); // forget the number
        Controller.Save();
        if (newLanguage) App.Current.RebuildWindow();
        _ = Controller.ApplySettingsAsync();
    }

    void ReadPorts()
    {
        static int Port(string? s) => int.TryParse(s?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is > 0 and < 65536 ? p : 0;
        // Untouched fields do not count: connecting may have moved the ports since they were shown.
        if ((HttpPort.Text, SocksPort.Text) == _shownPorts) { ShowPorts(); return; }
        var (http, socks) = (Port(HttpPort.Text), Port(SocksPort.Text));
        if (http != 0 && socks != 0 && http != socks) { Settings.HttpPort = http; Settings.SocksPort = socks; }
        else if (!HttpPort.IsKeyboardFocusWithin && !SocksPort.IsKeyboardFocusWithin) ShowPorts();
    }

    void ShowPorts()
    {
        HttpPort.Text = Settings.HttpPort.ToString(CultureInfo.InvariantCulture);
        SocksPort.Text = Settings.SocksPort.ToString(CultureInfo.InvariantCulture);
        _shownPorts = (HttpPort.Text, SocksPort.Text);
    }

    /// <summary>This link makes Telegram offer to use our proxy; the user confirms there.</summary>
    internal string TelegramLink => $"tg://socks?server=127.0.0.1&port={Settings.SocksPort}";

    void ShowShareGuide(object? sender, RoutedEventArgs e) => App.Current.View?.ShowDrawer(new ShareGuide());

    void ConnectTelegram(object? sender, RoutedEventArgs e)
    {
        ReadPorts();
        if (!Platform.Open(TelegramLink)) Controller.Notify(Strings.Get("telegramMissing"), Strings.Get("telegramManual", Settings.SocksPort), true);
    }

    void OpenLogs(object? sender, RoutedEventArgs e) => App.Current.View?.Open(typeof(LogsPage));
}
