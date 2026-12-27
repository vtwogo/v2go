using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

/// <summary>The same rules as the form of the Windows app.</summary>
public sealed partial class ServerForm : UserControl
{
    readonly Server _original;

    public ServerForm(Server s)
    {
        _original = s;
        InitializeComponent();
        Protocol.ItemsSource = Enum.GetValues<ProxyProtocol>();
        Transport.ItemsSource = WithCurrent(["tcp", "ws", "httpupgrade", "xhttp", "grpc", "h2", "kcp", "quic"], s.Network);
        Method.ItemsSource = WithCurrent([.. ShareLink.SsMethods], s.Method);
        Fingerprint.ItemsSource = WithCurrent(["", "chrome", "firefox", "safari", "ios", "android", "edge", "random"], s.Fingerprint);
        NameBox.Text = s.Name; Address.Text = s.Address; Port.Text = s.Port.ToString(CultureInfo.InvariantCulture); Secret.Text = s.Secret;
        Host.Text = s.Host; PathBox.Text = s.Path; Sni.Text = s.Sni; PublicKey.Text = s.RealityKey; ShortId.Text = s.RealityShortId; Insecure.IsChecked = s.AllowInsecure; Obfs.Text = s.ObfsPassword;
        Flow.ItemsSource = WithCurrent(["", "xtls-rprx-vision"], s.Flow);
        Flow.SelectedItem = s.Flow;
        Security.ItemsSource = (string[])[Strings.Get("none"), "TLS", "REALITY"];
        Security.SelectedIndex = s.Reality ? 2 : s.Tls ? 1 : 0;
        Transport.SelectedItem = s.Network == "hysteria2" ? "tcp" : s.Network;
        Method.SelectedItem = s.Method == "" ? "aes-256-gcm" : s.Method;
        Fingerprint.SelectedItem = s.Fingerprint;
        Protocol.SelectedItem = s.Protocol;
    }

    static string Text(TextBox box) => box.Text?.Trim() ?? "";

    static List<string> WithCurrent(List<string> known, string current)
    {
        if (current is not ("" or "hysteria2") && !known.Contains(current)) known.Add(current);
        return known;
    }

    ProxyProtocol Kind => (ProxyProtocol)Protocol.SelectedItem!;

    bool Vless => Kind == ProxyProtocol.Vless;
    bool Reality => Kind is ProxyProtocol.Vless or ProxyProtocol.Trojan && Security.SelectedIndex == 2;
    bool Tls => Kind == ProxyProtocol.Hysteria2 || (Kind != ProxyProtocol.Shadowsocks && Security.SelectedIndex == 1);
    // XTLS Vision works on a plain TCP stream inside TLS or REALITY.
    bool CanFlow => Vless && (Tls || Reality) && (string)Transport.SelectedItem! == "tcp";

    void Refresh(object? sender, RoutedEventArgs e)
    {
        if (Protocol.SelectedItem is null || Transport.SelectedItem is null || Security.SelectedItem is null) return; // still filling the form
        var ss = Kind == ProxyProtocol.Shadowsocks;
        var hy2 = Kind == ProxyProtocol.Hysteria2;
        MethodPanel.IsVisible = ss;
        TransportPanel.IsVisible = HostPanel.IsVisible = !ss && !hy2;
        TlsPanel.IsVisible = !ss;
        SecurityPanel.IsVisible = FingerprintPanel.IsVisible = !hy2;
        ObfsPanel.IsVisible = hy2;
        FlowPanel.IsVisible = CanFlow;
        TlsDetails.IsVisible = Tls || Reality;
        RealityPanel.IsVisible = Reality;
        Insecure.IsVisible = !Reality;
    }

    public void ShowError()
    {
        Error.Text = Strings.Get(Reality && !ShareLink.IsRealityKey(Text(PublicKey)) ? "invalidReality" : "invalidServer");
        Error.IsVisible = true;
        Error.BringIntoView();
    }

    /// <summary>The edited server, or null if it is not valid.</summary>
    public Server? Result()
    {
        var ss = Kind == ProxyProtocol.Shadowsocks;
        var hy2 = Kind == ProxyProtocol.Hysteria2;
        if (!int.TryParse(Text(Port), NumberStyles.None, CultureInfo.InvariantCulture, out var port)) return null;
        if (Reality && !ShareLink.IsRealityKey(Text(PublicKey))) return null;
        var network = hy2 ? "hysteria2" : ss ? "tcp" : (string)Transport.SelectedItem!;
        var sameNetwork = network == _original.Network;
        var edited = _original with
        {
            Name = Text(NameBox), Protocol = Kind, Address = Text(Address), Port = port, Secret = Text(Secret),
            Method = ss ? (string)Method.SelectedItem! : "", Network = network,
            HeaderType = sameNetwork ? _original.HeaderType : "none",
            Mode = sameNetwork ? _original.Mode : "", Extra = sameNetwork ? _original.Extra : "",
            Host = ss || hy2 ? "" : Text(Host), Path = ss || hy2 ? "" : Text(PathBox),
            Tls = Tls, Sni = ss ? "" : Text(Sni),
            Fingerprint = ss || hy2 ? "" : (string)Fingerprint.SelectedItem!, AllowInsecure = !ss && Insecure.IsChecked == true,
            RealityKey = Reality ? Text(PublicKey) : "", RealityShortId = Reality ? Text(ShortId) : "",
            RealitySpider = Reality ? _original.RealitySpider : "", RealityVerify = Reality ? _original.RealityVerify : "",
            // With VLESS encryption, Vision may also run where this form does not offer it; keep that.
            Flow = CanFlow ? (string)Flow.SelectedItem! : Vless && sameNetwork && _original.Encryption != "" ? _original.Flow : "",
            ObfsPassword = hy2 ? Text(Obfs) : "", PinSha256 = hy2 ? _original.PinSha256 : "",
            Encryption = Vless ? _original.Encryption : "",
        };
        // Nothing but the name changed: keep the original link, which may hold options this form does not show.
        if (edited with { Name = _original.Name } == _original && _original.SourceLink is not null) return edited;
        // Parsing the generated link applies the same validation and support checks as an import.
        if (!ShareLink.TryParse(ShareLink.ToLink(edited with { SourceLink = null }), out var parsed)) return null;
        // Plugins and other kinds of obfuscation cannot be edited here, so such a server stays marked as unsupported.
        var unsupported = parsed.Unsupported == UnsupportedFeature.None && _original.Protocol == Kind
            && (_original.Unsupported == UnsupportedFeature.ShadowsocksPlugin
                || (_original.Unsupported == UnsupportedFeature.HysteriaObfs && edited.ObfsPassword == _original.ObfsPassword))
            ? _original.Unsupported : parsed.Unsupported;
        return edited with { Name = parsed.Name, SourceLink = null, Unsupported = unsupported };
    }
}
