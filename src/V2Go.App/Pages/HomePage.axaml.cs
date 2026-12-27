using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

/// <summary>A shortcut at the bottom of the home page: a flag or an icon, and what it does.</summary>
public sealed record QuickCard(string Label, string Name, IImage? Flag, Geometry? Icon, Func<Task> Use, string? Tip = null);

public sealed partial class HomePage : UserControl
{
    readonly AppController _controller = App.Controller;
    const double Radius = 76, ShareHeight = 44, Gap = 14;
    readonly TranslateTransform _place = new(), _sharePlace = new();

    public HomePage()
    {
        InitializeComponent();
        DataContext = _controller;
        Connect.Classes.Set("moves", Look.Motion);
        Connect.RenderTransform = _place;
        Share.RenderTransform = _sharePlace;
        Map.CenterMoved += at => (_place.Y, _sharePlace.Y) = (at.Y - Connect.Bounds.Height / 2, at.Y + Radius + Gap);
        if (Look.Tv) { ShapeForTv(); return; }
        LayoutUpdated += (_, _) =>
        {
            if (Texts.TranslatePoint(new(0, Texts.Bounds.Height), Map) is { } top && Cards.TranslatePoint(default, Map) is { } bottom)
            {
                // A low window has no room for it; the switch is in the settings too.
                Share.IsVisible = _controller.IsConnected && bottom.Y - top.Y >= 252;
                Map.Between(top.Y, bottom.Y, Share.IsVisible ? ShareHeight + Gap : 0);
            }
        };
    }

    /// <summary>A wide screen: the globe with its button on one side, everything else on the other.</summary>
    void ShapeForTv()
    {
        Brand.IsVisible = false;
        Map.Whole = true;
        Side.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Texts.Margin = new(0, 0, 0, 26);
        Root.SizeChanged += (_, e) =>
        {
            var (left, right) = (Math.Round(e.NewSize.Width * 0.52), Math.Round(e.NewSize.Width * 0.48));
            Map.Margin = Connect.Margin = new(0, 0, right, 0);
            Side.Margin = new(left + 8, 48, 24, 24);
            Map.Between(44, e.NewSize.Height - 20, 0);
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _controller.PropertyChanged += OnChanged;
        _controller.SpeedsChanged += ShowSpeeds;
        _controller.Servers.CollectionChanged += OnListChanged;
        Refresh();
        ShowUpdate();
        ShowTime();
        ShowSpeeds();
        // From now on changes are animated; opening the page is not.
        Quick.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.35) }];
        Traffic.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.35) }];
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _controller.PropertyChanged -= OnChanged;
        _controller.SpeedsChanged -= ShowSpeeds;
        _controller.Servers.CollectionChanged -= OnListChanged;
        base.OnDetachedFromVisualTree(e);
    }

    void OnListChanged(object? sender, EventArgs e) => ShowCards();

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppController.Selected) or nameof(AppController.State)) Refresh();
        if (e.PropertyName == nameof(AppController.NewVersion)) ShowUpdate();
        if (e.PropertyName == nameof(AppController.DurationText)) ShowTime();
        if (e.PropertyName == nameof(AppController.SharePort)) ShareSwitch.IsChecked = _controller.SharePort > 0;
    }

    void ShowTime()
    {
        Time.Show(_controller.DurationText, _controller.IsConnected && IsLoaded);
    }

    void ShowSpeeds()
    {
        DownGraph.Show([.. _controller.Speeds.Select(s => s.Down)]);
        UpGraph.Show([.. _controller.Speeds.Select(s => s.Up)]);
    }

    void Refresh()
    {
        var (selected, on) = (_controller.Selected, _controller.IsConnected);
        Status.IsVisible = on;
        ShareSwitch.IsChecked = _controller.SharePort > 0;
        Flag.Source = selected?.Flag;
        FlagBox.IsVisible = selected?.Flag is not null;
        ServerText.Text = selected?.Name ?? Strings.Get("noServer");
        ToolTip.SetTip(ServerName, selected is null ? null : $"{selected.Name}\n{selected.Subtitle}{selected.LatencySuffix}");
        AutomationProperties.SetName(ServerName, $"{Strings.Get("change")}: {selected?.Name}");
        Connect.Content = Strings.Get(_controller.State switch { ConnectionState.Connected => "connected", ConnectionState.Connecting => "connecting", _ => "notConnected" });
        AutomationProperties.SetName(Connect, Strings.Get(_controller.State == ConnectionState.Disconnected ? "connect" : "disconnect"));
        // Speeds take the place of the shortcuts while connected.
        (Quick.Opacity, Quick.IsHitTestVisible) = (on ? 0 : 1, !on);
        (Traffic.Opacity, Traffic.IsHitTestVisible) = (on ? 1 : 0, on);
        Quick.IsEnabled = !on;
        ShowCards();
        Map.Show(selected is null ? null : Country.FromName(selected.Server.Name), _controller.State);
    }

    /// <summary>The fastest server, the chosen one and another from a different country; an empty place offers to add a config. Without any config, one white button does.</summary>
    void ShowCards()
    {
        Geometry Icon(string name) => (Geometry)Application.Current!.FindResource(name)!;
        var usable = _controller.Servers.Where(s => s.IsSupported).ToList();
        var cards = new List<QuickCard>();
        if (usable.Count > 1) cards.Add(new(Strings.Get("quick"), Strings.Get("viewFastest"), null, Icon("Flash"), ConnectFastest));
        cards.AddRange(usable.OrderBy(s => s != _controller.Selected).ThenBy(s => s.Failed).ThenBy(s => s.Latency ?? int.MaxValue)
            .DistinctBy(s => Country.FromName(s.Server.Name) ?? s.Server.Id).Take(2)
            .Select(s => new QuickCard(s.LatencyText is { Length: > 0 } ms ? ms : Strings.Get("suggested"), s.Name, s.Flag, Icon("Globe"), () => _controller.ToggleAsync(s), $"{s.Name}\n{s.Subtitle}")));
        if (cards.Count < 3) cards.Add(new(Strings.Get("servers"), Strings.Get("addConfig"), null, Icon("Add"), () => { OpenServers(null, new()); return Task.CompletedTask; }));
        Quick.ItemsSource = cards;
        Quick.IsVisible = _controller.Servers.Any();
        AddFirst.IsVisible = !Quick.IsVisible && !_controller.IsConnected;
    }

    async Task ConnectFastest()
    {
        if (_controller.State == ConnectionState.Disconnected) await _controller.ConnectAsync(fastest: true);
    }

    async void UseCard(object? sender, RoutedEventArgs e) => await ((QuickCard)((Control)sender!).DataContext!).Use();

    async void Toggle(object? sender, RoutedEventArgs e)
    {
        if (_controller.Selected is null) OpenServers(sender, e);
        else await _controller.ToggleAsync();
    }

    void ShowUpdate()
    {
        UpdateText.Text = Strings.Get("updateReady", _controller.NewVersion ?? "");
        // With a remote control the notice is above the name of the server, and the tabs are above the notice.
        Avalonia.Input.XYFocus.SetUp(ServerName, _controller.NewVersion is null ? null! : UpdateGet);
    }

    void GetUpdate(object? sender, RoutedEventArgs e) => _controller.GetUpdate();
    void CloseUpdate(object? sender, RoutedEventArgs e)
    {
        _controller.CloseUpdate();
        if (Look.Tv) Connect.Focus(Avalonia.Input.NavigationMethod.Directional); // the button under the remote control is gone
    }

    void ToggleShare(object? sender, RoutedEventArgs e) => _controller.Share(ShareSwitch.IsChecked == true);
    void ShowGuide(object? sender, RoutedEventArgs e) => App.Current.View?.ShowDrawer(new ShareGuide());

    void OpenServers(object? sender, RoutedEventArgs e) => App.Current.View?.Open(typeof(ServersPage));
}
