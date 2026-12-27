using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

/// <summary>How to connect another device to the shared connection, step by step.</summary>
public sealed partial class ShareGuide : UserControl
{
    // The network may change while this is open, as when the user turns the hotspot on.
    readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(2) };

    public ShareGuide()
    {
        InitializeComponent();
        _look.Tick += async (_, _) => await RefreshAsync();
        Choose("Iphone");
        // A Mac or a television is mostly on the Wi-Fi at home, and can rarely make a hotspot.
        var wifi = Look.Tv || OperatingSystem.IsMacOS();
        (ByWifi.IsChecked, ByHotspot.IsChecked) = (wifi, !wifi);
        ShowWay(wifi);
    }

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _look.Start(); await RefreshAsync(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { _look.Stop(); base.OnDetachedFromVisualTree(e); }

    void ChooseWay(object? sender, RoutedEventArgs e) => ShowWay(sender == ByWifi);
    void ShowWay(bool wifi)
    {
        var way = wifi ? "Wifi" : "Hotspot";
        (WayHint.Text, First.Text, FirstHint.Text, Step1.Text, Your.Text) = (Strings.Get($"shareWay{way}Hint"), Strings.Get("shareFirst" + way), Strings.Get($"shareFirst{way}Hint"), Strings.Get("shareStep" + way), Strings.Get("shareYour" + way));
    }

    void ChooseSystem(object? sender, RoutedEventArgs e) => Choose((string)((Control)sender!).Tag!);
    void Choose(string system)
    {
        (Step2.Text, Step3.Text, TvNote.IsVisible) = (Strings.Get($"share{system}2"), Strings.Get($"share{system}3"), system == "Tv");
        // Only where the button looks the same for everyone, or nearly so
        (Sample.IsVisible, SampleWord.IsVisible, SampleIcon.IsVisible) = (system is "Iphone" or "Android" or "Mac", system == "Mac", system != "Mac");
        SamplePath.Data = (Geometry)Application.Current!.FindResource(system == "Iphone" ? "Info" : "Settings")!;
    }

    async Task RefreshAsync()
    {
        var address = await Task.Run(LanShare.Address);
        var port = App.Controller.SharePort;
        (Server.Text, Port.Text) = (address?.ToString() ?? "–", (port > 0 ? port : LanShare.UsualPort).ToString());
        (Where.IsVisible, NoNetwork.IsVisible) = (address is not null, address is null);
        Devices.IsVisible = App.Controller.ShareDevices > 0;
        Devices.Text = Strings.Get("shareDevices", App.Controller.ShareDevices);
    }
}
