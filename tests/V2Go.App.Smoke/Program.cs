using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using V2Go.App;
using V2Go.App.Pages;
using V2Go.App.Services;
using V2Go.Core;

// Tours the app without showing a window. On macOS it does not touch the network settings; on Windows it checks the real proxy setting and puts it back.
// Usage: V2Go.App.Smoke <folder for pictures> <folder with v2ray, xray, geoip.dat, geosite.dat>
var (output, cores) = (args[0], args[1]);
Directory.CreateDirectory(output);
var link = Path.Combine(AppContext.BaseDirectory, "core");
if (cores != "" && !Directory.Exists(link)) Directory.CreateSymbolicLink(link, Path.GetFullPath(cores));

UsageCount.Address = UpdateCheck.Address = ""; Warp.Address = "http://127.0.0.1:9"; // the tour must not reach the real server
var failed = 0;
void Check(string name, bool ok, object? detail = null) { if (!ok) failed++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {detail}"); }

AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();
var tour = TourAsync();
_ = tour.ContinueWith(_ => Dispatcher.UIThread.Post(() => Dispatcher.UIThread.BeginInvokeShutdown(DispatcherPriority.Send)));
Dispatcher.UIThread.MainLoop(CancellationToken.None);
if (tour.Exception is { } e) { Console.WriteLine("FAIL " + e); failed++; }
Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
return failed;

async Task TourAsync()
{
#if MACOS
    // ---- System proxy, against a pretend networksetup ----
    var state = new Dictionary<string, string>
    {
        ["webproxy"] = "Enabled: No\nServer: 10.1.1.1\nPort: 8080\nAuthenticated Proxy Enabled: 0\n", ["securewebproxy"] = "Enabled: Yes\nServer: old.example\nPort: 3128\nAuthenticated Proxy Enabled: 0\n",
        ["autoproxyurl"] = "URL: (null)\nEnabled: No\n", ["bypass"] = "*.local\n169.254/16\n",
    };
    var before = string.Join('|', state.Values);
    bool refuse = false, needsAdmin = false;
    SystemProxy.Devices = () => ["en0", "lo0"];
    SystemProxy.Tool = a =>
    {
        if (a[0] == "-listnetworkserviceorder") return (0, "An asterisk (*) denotes that a network service is disabled.\n(1) USB LAN\n(Hardware Port: USB LAN, Device: en7)\n\n(2) Wi-Fi\n(Hardware Port: Wi-Fi, Device: en0)\n\n(3) A VPN\n(Hardware Port: com.example, Device: )\n");
        if (a[1] != "Wi-Fi") return (1, "wrong service " + a[1]);
        if (a[0].StartsWith("-set") && refuse) return (0, "** Error: The parameters were not valid.");
        if (a[0].StartsWith("-set") && needsAdmin) return (14, "** Error: Command requires admin privileges.");
        switch (a[0])
        {
            case "-getwebproxy" or "-getsecurewebproxy" or "-getautoproxyurl": return (0, state[a[0][4..]]);
            case "-getproxybypassdomains": return (0, state["bypass"]);
            case "-setwebproxy" or "-setsecurewebproxy": state[a[0][4..]] = $"Enabled: Yes\nServer: {a[2]}\nPort: {a[3]}\nAuthenticated Proxy Enabled: 0\n"; return (0, "");
            case "-setwebproxystate" or "-setsecurewebproxystate" or "-setautoproxystate":
                var key = a[0][4..^5]; if (key == "autoproxy") key = "autoproxyurl";
                state[key] = state[key].Replace("Enabled: Yes\n", "Enabled: No\n", StringComparison.Ordinal); if (a[2] == "on") state[key] = "Enabled: Yes" + state[key]["Enabled: No".Length..]; return (0, "");
            case "-setproxybypassdomains": state["bypass"] = string.Join('\n', a[2..]) + "\n"; return (0, "");
        }
        return (1, "unknown " + a[0]);
    };
    var proxyFolder = Directory.CreateTempSubdirectory().FullName;
    var proxy = new SystemProxy(proxyFolder);
    proxy.Restore();
    Check("proxy untouched when never enabled", string.Join('|', state.Values) == before);
    proxy.Enable(10809);
    Check("proxy on", state["webproxy"].StartsWith("Enabled: Yes\nServer: 127.0.0.1\nPort: 10809") && state["securewebproxy"].Contains("127.0.0.1") && state["bypass"].Contains("192.168"));
    new SystemProxy(proxyFolder).Restore(); // as after a crash
    Check("proxy restored after a crash", string.Join('|', state.Values) == before, string.Join('|', state.Values).Replace('\n', ' '));
    refuse = true;
    var refused = false;
    try { proxy.Enable(10809); } catch (IOException) { refused = true; }
    Check("a refused proxy change is reported", refused);
    refuse = false;
    proxy.Restore();
    needsAdmin = true;
    SystemProxy.Permit = () => false;
    refused = false;
    try { proxy.Enable(10809); } catch (IOException) { refused = true; }
    proxy.Restore();
    Check("proxy without permission is reported", refused && string.Join('|', state.Values) == before);
    SystemProxy.Permit = () => { needsAdmin = false; return true; };
    proxy.Enable(10809);
    Check("proxy on once permission is given", state["webproxy"].Contains("127.0.0.1"));
    proxy.Restore();
    Check("proxy restored with permission", string.Join('|', state.Values) == before);

    const bool setProxy = false;
#else
    const bool setProxy = true;
    static string ProxyState()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        return $"{key.GetValue("ProxyEnable") ?? 0} {key.GetValue("ProxyServer")}";
    }
    var proxyBefore = ProxyState();
#endif

    // ---- The app ----
    var data = Path.Combine(output, "data");
    if (Directory.Exists(data)) Directory.Delete(data, true);
    var ports = CoreProcess.FreePorts(2);
    var sub = new Subscription { UpdatedAt = DateTimeOffset.Now, Name = "Sample", Url = "https://example.com/sub", UsedBytes = 12_900_000_000, TotalBytes = 53_700_000_000, ExpiresAt = DateTimeOffset.Now.AddDays(21) };
    const string id = "b831381d-6324-4d53-ad4f-8cda48b30811";
    string[] links =
    [
        $"vless://{id}@127.0.0.1:9?security=tls&type=ws&host=example.com&path=%2F&fp=chrome#Germany 1", "trojan://pw@127.0.0.1:9?sni=example.com#Netherlands",
        $"vless://{id}@127.0.0.1:9?security=reality&flow=xtls-rprx-vision&pbk={Convert.ToBase64String(new byte[32]).TrimEnd('=')}&sid=ab12&sni=example.com&fp=chrome#Finland",
        "hysteria2://pw@127.0.0.1:9?insecure=1#فنلاند ۲", "hysteria2://pw@127.0.0.1:9?insecure=1&obfs=salamander&obfs-password=secret#Sweden",
        "ss://YWVzLTI1Ni1nY206cHc=@127.0.0.1:9?plugin=x#France", "trojan://pw@127.0.0.1:9?sni=example.com#VIP",
    ];
    var saved = new AppData { Settings = { Language = "en", HttpPort = ports[0], SocksPort = ports[1], TestUrl = "http://127.0.0.1:9/", SetSystemProxy = setProxy, FullTunnel = false }, Subscriptions = { sub } };
    saved.Servers.AddRange(ShareLink.ParseMany(string.Join('\n', links)).Select((s, i) => s with { SubscriptionId = i > 0 ? sub.Id : null }));
    saved.SelectedServerId = saved.Servers[0].Id;
    new DataStore(data).Save(saved);
    var english = Strings.Load("en");
    foreach (var (code, flag, name) in Strings.Languages)
    {
        var texts = Strings.Load(code);
        string Places(string t) => string.Concat(System.Text.RegularExpressions.Regex.Matches(t, @"\{\d\}").Select(m => m.Value).Order());
        Check($"{name} is complete", texts.Count == english.Count && english.All(t => texts.TryGetValue(t.Key, out var own) && own != "" && Places(own) == Places(t.Value)) && Flags.Of(flag) is not null && CountryChoice.All().Count > 200);
    }
    App.Start(data);
    var c = App.Controller;
    var notices = new List<string>();
    c.Notified += (title, message, _) => notices.Add(title + " " + message);
    Look.Motion = true;
    Look.Opening = false; // it would cover the first pictures

    MainWindow W() => App.Current.MainWindow!;
    async Task Settle(int ms = 700) { for (var t = 0; t < ms; t += 20) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(20); } }
    void Shot(string name) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); W().CaptureRenderedFrame()?.Save(Path.Combine(output, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
    T Find<T>(string? name = null) where T : Control => W().GetVisualDescendants().OfType<T>().First(x => name is null || x.Name == name);
    Rect Box(string name) { var x = Find<Control>(name); return new Rect(x.Bounds.Size).TransformToAABB(x.TransformToVisual(W())!.Value); }
    void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));

    if (args.ElementAtOrDefault(2) == "inside") { App.Current.ShowWindow(); await InsideWarpAsync(); return; }
    if (args.ElementAtOrDefault(2) == "warp") { App.Current.ShowWindow(); await c.ImportAsync("trojan://new@127.0.0.1:9#One"); await FreeWarpAsync(); return; }
    if (args.ElementAtOrDefault(2) == "tv") { App.Current.ShowWindow(); await c.ImportAsync("trojan://new@127.0.0.1:9#One"); foreach (var l in (string[])["en", "fa"]) { c.Settings.Language = l; c.Relocalize(); await TvNoticeAsync(); } return; } // only this part
    App.Current.ShowWindow();
    foreach (var language in Strings.Languages.Select(l => l.Code).OrderBy(l => l == "fa")) // the rest of the tour is in Persian
    {
        c.Settings.Language = language;
        App.Current.RebuildWindow();
        foreach (var page in (Type[])[typeof(HomePage), typeof(ServersPage), typeof(LogsPage), typeof(SettingsPage)])
        {
            W().View.Open(page);
            await Settle(language is "en" or "fa" ? 700 : 300);
            Check($"{language} {page.Name}", Strings.Language == language && W().View.Page?.GetType() == page && W().View.Page!.Bounds.Width > 400);
            Shot($"{language}-{page.Name}");
        }
    }
    // One page at a time, also when tabs are changed faster than they move.
    var single = true;
    foreach (var page in (Type[])[typeof(ServersPage), typeof(SettingsPage), typeof(HomePage), typeof(LogsPage), typeof(ServersPage)])
    {
        W().View.Open(page);
        for (var i = 0; i < 4; i++)
        {
            if (i > 0) await Settle(20);
            single &= W().GetVisualDescendants().OfType<UserControl>().Where(x => x.GetType().Namespace == typeof(HomePage).Namespace && x.IsEffectivelyVisible).Select(x => x.GetType()).SequenceEqual([page]);
        }
    }
    Check("only the chosen page is visible while tabs change", single);
    await Settle(300);
    Check("the page has arrived", W().View.Page! is { Opacity: 1 } arrived && Math.Abs(arrived.TranslatePoint(default, arrived.GetVisualParent()!)!.Value.X) < 0.5);
    W().View.Open(typeof(SettingsPage)); await Settle(300);
    var left = (SettingsPage)W().View.Page!;
    left.Scroller.ScrollToEnd(); await Settle(100);
    var place = left.Scroller.Offset.Y;
    Press(left.LogsRow.GetVisualDescendants().OfType<Button>().First()); await Settle(300);
    Check("settings open the logs", W().View.Page is LogsPage && Find<UniformGrid>("Nav").Children.OfType<RadioButton>().Last().IsChecked == true);
    Press(Find<UniformGrid>("Nav").Children.OfType<RadioButton>().Last()); await Settle(300);
    Check("and the settings are as before", W().View.Page == left && place > 0 && Math.Abs(left.Scroller.Offset.Y - place) < 1, $"{place} {left.Scroller.Offset.Y}");
    { // the light of the tab bar glides, and ends exactly on its tab, also from right to left and when changed on the way
        double Off(int tab) { var (l, t) = (Find<Border>("Light"), Find<UniformGrid>("Nav").Children[tab]); return Math.Abs(l.TranslatePoint(new(l.Bounds.Width / 2, 0), W())!.Value.X - t.TranslatePoint(new(t.Bounds.Width / 2, 0), W())!.Value.X); }
        var clock = System.Diagnostics.Stopwatch.StartNew(); List<string> path = [];
        W().View.Open(typeof(HomePage)); path.Add($"opened {clock.ElapsedMilliseconds}ms");
        for (var i = 0; i < 6; i++) { await Settle(20); path.Add($"{clock.ElapsedMilliseconds}ms {Off(0):0}"); }
        var between = Off(0) > 1; Shot("tabs-moving");
        W().View.Open(typeof(ServersPage)); await Settle(60); W().View.Open(typeof(SettingsPage)); await Settle(700);
        var (last, wide) = (Off(2), Off(0)); W().View.Open(typeof(HomePage)); await Settle(700);
        Check("the light of the tab bar glides to its tab", between && last < 0.5 && Off(0) < 0.5 && wide > 150, $"{last:0.0} {Off(0):0.0} {wide:0}; {string.Join(", ", path)}"); Console.WriteLine("tabs: " + string.Join(", ", path));
        W().View.Open(typeof(SettingsPage)); await Settle(300);
    }
    W().View.Open(typeof(HomePage)); await Settle(60); Shot("slide");
    await Settle();
    Check("server name opens the list", Find<Button>("ServerName").IsVisible && Find<Image>("Flag").Source is not null);
    Check("shortcuts, but no time or speeds while disconnected", !Find<StackPanel>("Status").IsVisible && Find<UniformGrid>("Traffic").Opacity == 0 && Find<ItemsControl>("Quick").ItemCount == 3);

    W().View.Open(typeof(SettingsPage)); await Settle();
    // Settings
    var settings = (SettingsPage)W().View.Page!;
    Check("telegram link", settings.TelegramLink == $"tg://socks?server=127.0.0.1&port={ports[1]}");
    settings.CountryBox.SelectedItem = settings.Countries.First(x => x.Code == "de");
    await Settle(300);
    Check("country is saved", new DataStore(data).Load().Settings.DirectCountry == "de");
    settings.CountryBox.IsDropDownOpen = true; await Settle(300); Shot("countries"); settings.CountryBox.IsDropDownOpen = false;
    var proxyRow = settings.GetVisualDescendants().OfType<SettingRow>().First(r => r.Title == Strings.Get("systemProxy"));
    settings.TunnelSwitch.IsChecked = true; settings.TunnelSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle(200);
    Check("full tunnel is saved and replaces the proxy", new DataStore(data).Load().Settings.FullTunnel && !proxyRow.IsVisible);
    settings.Scroller.Offset = new(0, 420); await Settle(300); Shot("tunnel"); settings.Scroller.Offset = default;
    settings.TunnelSwitch.IsChecked = false; settings.TunnelSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle(200);
    Check("and can be switched off", !new DataStore(data).Load().Settings.FullTunnel && proxyRow.IsVisible);
    settings.ShowRules.IsChecked = true;
    settings.Scroller.Offset = new(0, 560); await Settle(300); Shot("settings-2");
    settings.Scroller.ScrollToEnd(); await Settle(300); Shot("settings-3");
    W().View.Open(typeof(ServersPage)); await Settle();

    // Servers
    Check("only what cannot run is unsupported", c.Servers.Count(s => !s.IsSupported) == 1);
    await c.PingAsync(c.Servers); await Settle(200);
    Check("unreachable servers fail the ping", c.Servers.Where(s => s.IsSupported).All(s => s.Failed && !s.IsTesting)); Shot("pinged");
    var obfs = c.Servers.First(s => s.Name == "Sweden").Server;
    var form = new ServerForm(obfs);
    var asked = W().View.AskAsync(Strings.Get("edit"), form, Strings.Get("save")); await Settle(700); Shot("form");
    form.Obfs.Text = "changed"; form.Port.Text = "8443";
    var edited = form.Result();
    Check("obfs can be edited", edited is { ObfsPassword: "changed", Port: 8443, IsSupported: true });
    Check("a form comes from the bottom", Math.Abs(Box("SheetBox").Bottom - W().Bounds.Height) < 1 && Box("SheetBox").Width > W().Bounds.Width - 2 && Box("SheetOk").Bottom < W().Bounds.Height, $"{Box("SheetBox")}");
    Press(W().View.SheetCancel); Check("cancel answers no", !await asked); await Settle(500);
    Check("and goes away", !W().View.Sheet.IsVisible && W().View.SheetContent.Content is null);
    asked = W().View.AskAsync("Pull", "Text", "OK"); await Settle(700);
    var pull = Box("SheetGrip").Center; W().MouseDown(pull, Avalonia.Input.MouseButton.Left); W().MouseMove(pull + new Point(0, 150)); await Settle(60); W().MouseUp(pull + new Point(0, 150), Avalonia.Input.MouseButton.Left); await Settle(500);
    Check("pulled down, it answers no", asked.IsCompleted && !asked.Result && !W().View.Sheet.IsVisible);
    var narrow = W().Width; W().Width = 1000; await Settle(300); asked = W().View.AskAsync("Wide", "Text", "OK"); await Settle(700); Shot("form-wide");
    Check("in a wide window it is in the middle", Math.Abs(Box("SheetBox").Center.X - 500) < 1 && Box("SheetBox").Bottom < W().Bounds.Height - 20 && !W().View.SheetGrip.IsVisible, $"{Box("SheetBox")}");
    Press(W().View.SheetOk); Check("the main button answers yes", await asked); await Settle(500); W().Width = narrow; await Settle(300);
    // WARP and DNS tunnels have forms of their own, which fit in every language.
    {
        var was = Strings.Language; List<string> bad = [];
        var warp = ShareLink.ParseMany("wireguard://yAnz5TF%2BlXXJte14tji3zlMNq%2Bhd2rYUIgJBgB3fBmk%3D@engage.cloudflareclient.com:2408?publickey=bmXOC%2BF1FxEMF9dyiK2H5%2F1SUtzH0JuVo51h2wPfgyo%3D&reserved=1,2,3&address=172.16.0.2%2F32#My WARP")[0];
        var dnstt = ShareLink.ParseMany("dnst://t.example.com/dnstt/ssh?pubkey=0000111122223333444455556666777788889999aaaabbbbccccddddeeeeffff&user=me&password=pw&resolver=8.8.8.8#Tunnel")[0];
        using (var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
        {
            var http = ShareLink.ParseMany($"masque://{Uri.EscapeDataString(Convert.ToBase64String(key.ExportECPrivateKey()))}@162.159.198.2:443?publickey={Uri.EscapeDataString(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))}&address=172.16.0.2#WARP")[0];
            var one = new ServerForm(http); var asking = W().View.AskAsync(Strings.Get("edit"), one, Strings.Get("save")); await Settle(500);
            one.NameBox.Text = "Mine";
            Check("WARP over HTTP/2 can be renamed and keeps its keys", one.Result() is { Name: "Mine", Protocol: ProxyProtocol.Masque } own && own.Secret == http.Secret && own.Id == http.Id && !one.SecretPanel.IsVisible && new ServerItem(http).Subtitle == "WARP · HTTP/2", new ServerItem(http).Subtitle);
            W().KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await asking; await Settle(500);
            Check("and is not offered for other configs", !new ServerForm(warp).Protocol.Items.Contains(ProxyProtocol.Masque));
        }
        foreach (var l in Strings.Languages.Select(x => x.Code))
            foreach (var s in (Server[])[warp, dnstt])
            {
                Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction;
                var one = new ServerForm(s); var asking = W().View.AskAsync(Strings.Get("edit"), one, Strings.Get("save")); await Settle(l is "en" or "fa" ? 600 : 120);
                if (l is "en" or "fa") Shot($"form-{s.Protocol}-{l}".ToLowerInvariant());
                var shown = one.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("label") && t.IsEffectivelyVisible).ToList();
                if (shown.Any(t => t.Text == "" || t.TextLayout.TextLines.Count > 1 || t.TextLayout.WidthIncludingTrailingWhitespace > t.Bounds.Width + 1) || shown.Count != (s == warp ? 9 : 8)) bad.Add($"{l} {s.Protocol} {shown.Count}");
                if (one.Result()?.SourceLink != s.SourceLink) bad.Add(l + " link");
                one.NameBox.Text = "New"; one.Address.Text = "other.example.com"; one.Secret.Text = s == warp ? warp.PublicKey : "new";
                if (one.Result() is not { SourceLink: null, Name: "New", Address: "other.example.com", IsSupported: true } changedOne || changedOne.Id != s.Id || ShareLink.ToLink(changedOne) == s.SourceLink) bad.Add(l + " edit");
                one.ServerKey.Text = "short"; if (one.Result() is not null) bad.Add(l + " wrong key");
                W().KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await asking; await Settle(l is "en" or "fa" ? 500 : 60);
            }
        Strings.Use(was); W().View.Root.FlowDirection = Strings.Direction;
        Check("forms of WARP and DNS tunnels work in every language", bad.Count == 0, string.Join(" | ", bad));
        Check("and the list calls them by their names", new ServerItem(warp).Subtitle == "WARP" && new ServerItem(dnstt).Subtitle == "DNSTT · SSH", new ServerItem(warp).Subtitle + " " + new ServerItem(dnstt).Subtitle);
    }
    await FreeWarpAsync();
    Check("unedited server keeps its link", new ServerForm(obfs).Result()?.SourceLink == obfs.SourceLink);
    var qr = QrCode.Create(links[0]); Check("qr code can be read back", QrCode.Read(qr) == links[0]);
    var count = c.Servers.Count;
    await W().Clipboard!.SetTextAsync("trojan://pw@127.0.0.1:9?sni=a.com#Japan");
    ((ServersPage)W().View.Page!).PasteNow(); await Settle(500);
    Check("paste adds a server", c.Servers.Count == count + 1, notices.LastOrDefault());

    // Connecting: once for each core, and through the relay
    foreach (var name in (string[])["Germany 1", "Finland", "Sweden"])
    {
        await c.ToggleAsync(c.Servers.First(s => s.Name == name)); await Settle(300);
        Check($"connect: {name}", c.IsConnected, notices.LastOrDefault());
        await c.DisconnectAsync();
    }
    await c.SelectAsync(c.Servers[0]);
    W().View.Open(typeof(HomePage)); await Settle();
    Press(Find<Button>("Connect")); await Settle(2500);
    Check("connect button", c.IsConnected && Find<StackPanel>("Status").IsVisible && Find<UniformGrid>("Traffic").Opacity == 1, c.StatusText);
    Shot("connected");
#if !MACOS
    Check("system proxy on", ProxyState() == $"1 127.0.0.1:{ports[0]}", ProxyState());
#endif
    W().View.Open(typeof(ServersPage)); await Settle(); Shot("active");
    W().View.Open(typeof(LogsPage)); await Settle(); Shot("logs");
    W().View.Open(typeof(HomePage)); await Settle();
    Press(Find<Button>("Connect")); await Settle();
    Check("disconnect button", c.State == ConnectionState.Disconnected && !CoreProcess.IsPortBusy(ports[0]));
    using (var holder = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp))
    {
        holder.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, ports[0])); // as Windows does for Hyper-V: taken, but nobody listens
        await c.ConnectAsync(); await Settle(300);
        Check("moves to another port if its own is taken", c.IsConnected && c.Settings.HttpPort != ports[0] && c.Settings.SocksPort == ports[1], notices.LastOrDefault());
        await c.DisconnectAsync();
        c.Settings.HttpPort = ports[0];
    }
    await c.SelectAsync(c.Servers.First(s => s.Name == "VIP")); await Settle(300);
    Check("no flag when the country is unknown", !Find<Border>("FlagBox").IsVisible); Shot("unknown");
    var card = Find<ItemsControl>("Quick").GetVisualDescendants().OfType<Button>().ElementAt(2);
    var wanted = ((QuickCard)card.DataContext!).Name;
    Press(card); await Settle(60); Shot("connecting"); await Settle(2500);
    Check("shortcut connects to its server", c.IsConnected && c.Selected?.Name == wanted, c.StatusText);
    c.Speeds.AddRange(Enumerable.Range(0, 30).Select(i => ((long)(4e6 + 3e6 * Math.Sin(i / 3.0)), (long)(4e5 + 3e5 * Math.Cos(i / 2.0)))));
    await Settle(1100); Shot("speeds");
    await c.DisconnectAsync();

    // Counting users, with a pretend statistics page that also answers the connection test
    Check("no counting without an address", !((SettingsPage)Activator.CreateInstance(typeof(SettingsPage))!).CountRow.IsVisible);
    // Not HttpListener, which Wine does not have.
    var page0 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    page0.Start();
    var url = $"http://{page0.LocalEndpoint}/";
    var pings = new System.Collections.Concurrent.ConcurrentQueue<string>();
    var asks = 0;
    async Task Answer(System.Net.Sockets.TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        var (text, buffer) = ("", new byte[4096]);
        while (true)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0) return;
            text += System.Text.Encoding.ASCII.GetString(buffer, 0, read);
            if (text.Contains("\r\n\r\n") && (!text.StartsWith("POST") || text.Contains('}'))) break;
        }
        var ping = text.StartsWith("POST /rest/v1/rpc/ping"); if (ping) pings.Enqueue(text);
        if (text.StartsWith("GET /releases/latest")) { asks++; await stream.WriteAsync("HTTP/1.1 302 Found\r\nLocation: https://example.com/releases/tag/v9.1.0\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray()); return; }
        await stream.WriteAsync(ping ? "HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\n\"ok\""u8.ToArray() : "HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray());
    }
    _ = Task.Run(async () => { while (true) _ = Answer(await page0.AcceptTcpClientAsync()); });
    (UsageCount.Address, UpdateCheck.Address, c.Settings.TestUrl) = (url, url.TrimEnd('/') + "/releases", url);
    await c.SelectAsync(c.Servers[0]);
    for (var i = 0; i < 2; i++) { await c.ConnectAsync(false); await Settle(3500); if (i == 0) await c.DisconnectAsync(); }
    Check("user is counted once", pings.Count == 1 && pings.First().Contains(c.Data.Usage.Id!) && new DataStore(data).Load().Usage.Sent is not null, $"{pings.Count} {c.StatusText}");
    // A newer version is told of on the home page, in every language, until the notice is closed.
    W().View.Open(typeof(HomePage)); await Settle(500);
    Check("a newer version is asked for once a day and told of", asks == 1 && c.NewVersion == "9.1.0" && Find<Border>("Update").IsEffectivelyVisible && Find<TextBlock>("UpdateText").Text!.Contains("9.1.0") && new DataStore(data).Load().Update.Found == "9.1.0", $"{asks} {c.NewVersion}"); Shot("update");
    {
        var (was, least0, tight) = (Strings.Language, W().MinWidth, new List<string>()); (W().MinWidth, W().Width) = (0, 360); await Settle(200);
        foreach (var l in Strings.Languages.Select(x => x.Code))
        {
            Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction; W().View.Open(typeof(SettingsPage)); await Settle(60); W().View.Open(typeof(HomePage)); await Settle(300);
            if (Find<TextBlock>("UpdateText") is var t && (t.TextLayout.TextLines.Count > 2 || !t.Text!.Contains("9.1.0")) || Box("Update").Width > 330 || Box("Update").Intersects(Box("ServerName")) || Box("Update").Intersects(Box("Connect").Deflate(34)) || Box("Update").Y < Box("Brand").Bottom || (string)Find<Button>("UpdateGet").Content! == "updateGet") tight.Add($"{l} {Box("Update")} {t.TextLayout.TextLines.Count} {Box("Connect")}");
            if (l is "fa" or "fr") Shot("update-" + l);
        }
        Check("its notice fits a narrow phone in every language", tight.Count == 0, string.Join(" | ", tight));
        (W().MinWidth, W().Width) = (least0, 460); Strings.Use(was); W().View.Root.FlowDirection = Strings.Direction; W().View.Open(typeof(SettingsPage)); await Settle(60); W().View.Open(typeof(HomePage)); await Settle(400);
    }
    Press(Find<Button>("UpdateClose")); await Settle(2500);
    Check("and stays away once it is closed", !Find<Border>("Update").IsVisible && asks == 1 && UpdateCheck.News(new DataStore(data).Load()) is null, asks);
    var starts = 0;
    c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(c.State) && c.State == ConnectionState.Connecting) starts++; };
    W().View.Open(typeof(SettingsPage)); await Settle(300);
    var row = ((SettingsPage)W().View.Page!).CountRow;
    ((SettingsPage)W().View.Page!).Scroller.ScrollToEnd(); await Settle(300); Shot("counting");
    Press(row.GetVisualDescendants().OfType<Switch>().First()); row.GetVisualDescendants().OfType<Switch>().First().IsChecked = false; await Settle(300);
    W().View.Open(typeof(HomePage)); await Settle(1500);
    var kept = new DataStore(data).Load();
    Check("and not after it is switched off", row.IsVisible && !kept.Settings.CountUsage && kept.Usage.Id is null && !UsageCount.IsDue(c.Data) && starts == 0 && c.IsConnected);
    // Changed settings are used at once, by a connection of their own.
    W().View.Open(typeof(SettingsPage)); await Settle(300);
    var changing = (SettingsPage)W().View.Page!;
    changing.CountryBox.SelectedItem = changing.Countries.First(x => x.Code == "fr"); await Settle(100);
    changing.CountryBox.SelectedItem = changing.Countries.First(x => x.Code == "ir"); await Settle(3500);
    Check("changed settings connect again by themselves, once", starts == 1 && c.IsConnected && c.Settings.DirectCountry == "ir", $"{starts} {c.StatusText}");
    changing.CountryBox.SelectedItem = changing.Countries.First(x => x.Code == "fr"); await Settle(100);
    changing.CountryBox.SelectedItem = changing.Countries.First(x => x.Code == "ir"); await Settle(2000);
    Check("but not if nothing is different in the end", starts == 1 && c.IsConnected, $"{starts}");
    // A server that stops answering later is noticed, and so is its return. The connection stays.
    AppController.Patience = 2;
    await c.ReconnectAsync(); await Settle(2500);
    var wellAtFirst = !c.IsTrouble && c.StatusText == Strings.Get("connected");
    c.Settings.TestUrl = "http://127.0.0.1:9/"; await Settle(9000);
    Check("a server that stops answering is noticed", wellAtFirst && c.IsTrouble && c.IsConnected && c.StatusText == Strings.Get("noResponse") && c.Shield == "", c.StatusText);
    c.WatchServer(true); var once = c.IsTrouble; c.WatchServer(true);
    Check("other sites that open end the trouble, even if the one of the test does not", once && !c.IsTrouble && c.StatusText == Strings.Get("connected") && !c.Selected!.Failed, c.StatusText);
    await Settle(9000); Check("and it comes back when they stop", c.IsTrouble && c.StatusText == Strings.Get("noResponse"), c.StatusText);
    c.Settings.TestUrl = url; await Settle(6000);
    Check("and so is its return", !c.IsTrouble && c.IsConnected && c.StatusText == Strings.Get("connected") && starts == 2, $"{c.StatusText} {starts}");
    AppController.Patience = 30;
    await c.DisconnectAsync();
    (UsageCount.Address, UpdateCheck.Address, c.Settings.TestUrl) = ("", "", "http://127.0.0.1:9/");
    Check("countries are in order", CountryChoice.All() is var all && all[0].Code == "" && all[1].Code != "ir" && all.Any(x => x.Code == "ir"), CountryChoice.All()[1].Name);

    // A subscription whose address does not answer is kept for another try.
    await c.ImportAsync("http://127.0.0.1:9/sub");
    Check("subscription is kept without a reply", c.Groups.Any(g => g.IsWaiting) && new DataStore(data).Load().Subscriptions.Count == 2, notices.LastOrDefault());
    W().View.Open(typeof(ServersPage)); await Settle(); Shot("waiting");
    // Its address and name can be changed; the configs of the new address then arrive.
    var panel = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    panel.Start();
    _ = Task.Run(async () =>
    {
        using var client = await panel.AcceptTcpClientAsync();
        _ = await client.GetStream().ReadAsync(new byte[4096]);
        await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 27\r\nConnection: close\r\n\r\ntrojan://a@x.com:443#Edited"u8.ToArray());
        await Task.Delay(500);
    });
    var waiting = c.Groups.First(g => g.IsWaiting);
    var more = W().GetVisualDescendants().OfType<Button>().First(b => b.Name == "More" && b.DataContext == waiting);
    ((MenuFlyout)more.Flyout!).ShowAt(more); await Settle(300); Shot("sub-menu");
    var editItem = ((MenuFlyout)more.Flyout).Items.OfType<MenuItem>().First(m => (string?)m.Header == Strings.Get("edit"));
    editItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); more.Flyout.Hide(); await Settle(300);
    var edit = (SubscriptionForm)W().View.SheetContent.Content!;
    Check("edit shows the saved address", edit.Url.Text == "http://127.0.0.1:9/sub");
    edit.Url.Text = "not an address"; Press(W().View.SheetOk); await Settle(700);
    Check("a wrong address is refused", edit.Error.IsVisible && W().View.Sheet.IsVisible); Shot("sub-edit");
    edit.Url.Text = $"http://127.0.0.1:{((System.Net.IPEndPoint)panel.LocalEndpoint).Port}/sub"; edit.NameBox.Text = "Renamed"; Press(W().View.SheetOk); await Settle(1500);
    var stored = new DataStore(data).Load();
    Check("subscription is edited and received", stored.Subscriptions.Count == 2 && stored.Subscriptions[1] is { Name: "Renamed", UpdatedAt: not null } es && stored.Servers.Any(x => x.SubscriptionId == es.Id && x.Name == "Edited"), notices.LastOrDefault());
    await c.EditSubscriptionAsync(c.Data.Subscriptions[1], "Again", c.Data.Subscriptions[1].Url);
    Check("a new name alone keeps the configs", c.Data.Subscriptions[1].Name == "Again" && c.Data.Servers.Any(x => x.Name == "Edited"));
    panel.Stop();
    await c.DeleteSubscriptionAsync(c.Data.Subscriptions[1]);
    Check("and can be deleted", c.Groups.All(g => !g.IsWaiting));
    // As users see it now
    W().View.Open(typeof(SettingsPage)); await Settle();
    var box = ((SettingsPage)W().View.Page!).LanguageBox;
    box.IsDropDownOpen = true; await Settle(300); Shot("language"); box.IsDropDownOpen = false;
    box.SelectedIndex = 1; await Settle(600);
    Check("a language is chosen in the settings", Strings.Language == "de" && new DataStore(data).Load().Settings.Language == "de" && ((SettingsPage)W().View.Page!).LanguageBox.SelectedIndex == 1 && CountryChoice.All().Any(x => x.Name == "Deutschland"));
    ((SettingsPage)W().View.Page!).LanguageBox.SelectedIndex = 0; await Settle(600);
    Check("and English again", Strings.Language == "en" && W().View.Page is SettingsPage); Shot("now-settings");
    W().View.Open(typeof(ServersPage)); await Settle(); Shot("now-servers");
    W().View.Open(typeof(HomePage)); await Settle(1500); Shot("now-home");
    foreach (var (page, buttons) in new[] { (typeof(HomePage), new[] { "quick", "plain" }), (typeof(ServersPage), ["main", "icon", "go", "segment", "tab"]) })
    {
        W().View.Open(page); await Settle();
        foreach (var kind in buttons)
        {
            var b = W().GetVisualDescendants().OfType<Button>().Cast<ContentControl>().Concat(W().GetVisualDescendants().OfType<RadioButton>()).First(x => x.Classes.Contains(kind) && x.IsEffectivelyVisible);
            W().MouseMove(b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), W())!.Value); await Settle(250);
            var inside = b.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(x => x.Name == "PART_ContentPresenter");
            Check($"hover: {kind}", b.IsPointerOver && inside.Background is null or Avalonia.Media.ISolidColorBrush { Color.A: 0 } && Equals(inside.Foreground, b.Foreground), $"{inside.Background} {inside.Foreground} {b.Foreground}");
            if (kind is "quick" or "main") Shot("hover-" + kind);
        }
    }
    W().MouseMove(new(1, 300)); W().View.Open(typeof(HomePage)); await Settle();
    await c.ToggleAsync(c.Servers[0]); await Settle(2500);
    c.Speeds.AddRange(Enumerable.Range(0, 30).Select(i => ((long)(4e6 + 3e6 * Math.Sin(i / 3.0)), (long)(4e5 + 3e5 * Math.Cos(i / 2.0)))));
    await Settle(1100); (c.DownloadTotal, c.UploadTotal, c.DownloadSpeed, c.UploadSpeed) = (Strings.Bytes(1.4e9), Strings.Bytes(2.1e8), Strings.Bytes(8.7e5, "/s"), Strings.Bytes(22000, "/s")); c.Shield = AppController.ShieldFor(true, ""); await Settle(600); Shot("now-connected");
    Check("nothing is promised without the full tunnel or an answer, and direct sites are named", AppController.ShieldFor(false, "") == "" && AppController.ShieldFor(true, "ir").Contains(DirectSites.Countries.First(x => x.Code == "ir").Names[Strings.Language]) && AppController.ShieldFor(true, "") == Strings.Get("ipHidden"));
    { // sharing with other devices, without connecting again
        var started = c.DurationText; var core = c.Data.Settings.HttpPort;
        var toggle = Find<Switch>("ShareSwitch");
        Check("sharing is offered under the button, clear of the rest", Find<Border>("Share").IsEffectivelyVisible && !Box("Share").Intersects(Box("Connect").Deflate(34)) && !Box("Share").Intersects(Box("Safe")), $"{Box("Share")} {Box("Connect")} {Box("Safe")}");
        toggle.IsChecked = true; Press(toggle); await Settle(500);
        Check("sharing starts at once and says how to go on", c.SharePort > 0 && c.IsConnected && c.Settings.AllowLan && CoreProcess.IsPortBusy(c.SharePort) && Find<Border>("ToastBox").Opacity == 1 && Find<Border>("ToastBox").IsHitTestVisible); Shot("share-on");
        var at = Box("ToastBox").Center; W().MouseDown(at, Avalonia.Input.MouseButton.Left); W().MouseUp(at, Avalonia.Input.MouseButton.Left); await Settle(120); Shot("share-moving"); await Settle(900);
        Check("the notice opens the guide", W().View.Drawer.IsVisible && Find<TextBlock>("Step3").Text == Strings.Get("shareIphone3") && Find<SelectableTextBlock>("Port").Text == c.SharePort.ToString() && Math.Abs(Box("DrawerBox").Bottom - W().Bounds.Height) < 1); Shot("share-guide");
        W().KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await Settle(600);
        Check("Escape closes the guide", !W().View.Drawer.IsVisible);
        { // in every language: the hotspot comes first, and the whole guide can be read
            var now = Strings.Language; List<string> bad = [];
            foreach (var l in Strings.Languages.Select(x => x.Code))
            {
                Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction; W().View.ShowDrawer(new ShareGuide()); await Settle(500);
                if (Find<RadioButton>("ByWifi").IsChecked != OperatingSystem.IsMacOS() || Find<TextBlock>("First").Text != Strings.Get(OperatingSystem.IsMacOS() ? "shareFirstWifi" : "shareFirstHotspot") || Box("Ways").Bottom > Box("Here").Y || Box("Here").Bottom > Box("First").Y || Box("First").Bottom > Box("There").Y || Box("There").Bottom > Box("Step2").Y || Find<TextBlock>("There").Text != Strings.Get("shareThere") || Find<Border>("Where").BorderThickness != default || Box("Share").X < 16 || Box("Share").Right > W().Width - 16) bad.Add(l);
                if (Find<UniformGrid>("Systems").GetVisualDescendants().OfType<TextBlock>().Any(x => x.TextLayout.WidthIncludingTrailingWhitespace > x.Bounds.Width + 1 || x.TextLayout.TextLines.Count > 1)) bad.Add(l + " names");
                if (Find<UniformGrid>("Ways").GetVisualDescendants().OfType<TextBlock>().Any(x => x.TextLayout.WidthIncludingTrailingWhitespace > x.Bounds.Width + 1 || x.TextLayout.TextLines.Count > 1)) bad.Add(l + " ways");
                if (l is "fa" or "en") Shot("share-guide-" + l);
                foreach (var way in (string[])["Hotspot", "Wifi", "Hotspot"])
                {
                    var by = Find<RadioButton>("By" + way); by.IsChecked = true; Press(by); await Settle(80);
                    if ((string[])[Find<TextBlock>("WayHint").Text!, Find<TextBlock>("First").Text!, Find<TextBlock>("FirstHint").Text!, Find<TextBlock>("Step1").Text!, Find<TextBlock>("Your").Text!] is var now2 && !now2.SequenceEqual(new[] { $"shareWay{way}Hint", "shareFirst" + way, $"shareFirst{way}Hint", "shareStep" + way, "shareYour" + way }.Select(k => Strings.Get(k))) || now2.Any(x => x.StartsWith("share")) || !Find<RadioButton>("Iphone").IsChecked!.Value) bad.Add(l + " " + way);
                }
                if (l is "fa" or "en") Shot("share-guide-hotspot-" + l);
                var tv = Find<UniformGrid>("Systems").Children.OfType<RadioButton>().Last(); tv.IsChecked = true; Press(tv); await Settle(120);
                if (Find<TextBlock>("Step3").Text != Strings.Get("shareTv3") || !Find<TextBlock>("TvNote").IsVisible) bad.Add(l + " tv");
                if (l == "fa") Shot("share-guide-tv");
                W().View.CloseDrawer(); await Settle(450);
            }
            Strings.Use(now); W().View.Root.FlowDirection = Strings.Direction; await Settle(200); Check("the guide has two ways, and each starts on this device and goes on to the other one, in every language", bad.Count == 0, string.Join(",", bad));
        }
        W().View.ShowDrawer(new ShareGuide()); await Settle(700);
        var grip = Box("Grip").Center; W().MouseDown(grip, Avalonia.Input.MouseButton.Left); W().MouseMove(grip + new Point(0, 40)); await Settle(60);
        var held = Box("Grip").Center.Y - grip.Y; W().MouseMove(grip + new Point(0, 320)); await Settle(60); W().MouseUp(grip + new Point(0, 320), Avalonia.Input.MouseButton.Left); await Settle(600);
        Check("the guide follows the finger and is pulled away", Math.Abs(held - 40) < 1 && !W().View.Drawer.IsVisible, $"{held}");
        toggle.IsChecked = false; Press(toggle); await Settle(200);
        Check("sharing stops, the connection stays", c.SharePort == 0 && c.IsConnected && !c.Settings.AllowLan && c.DurationText != "00:00:00");
    }
    {
        var before2 = Strings.Language; List<string> cut = [];
        foreach (var (code, _) in Strings.Languages.Select(l => (l.Code, 0)))
        {
            Strings.Use(code);
            foreach (var text in DirectSites.Countries.Select(x => AppController.ShieldFor(true, x.Code)).OrderByDescending(x => x.Length).Take(1).Append(AppController.ShieldFor(true, "")))
            {
                c.Shield = text; await Settle(60);
                if (Box("SafeText") is var line && (line.X < 20 || line.Right > W().Width - 20 || line.Width < 0.75 * Find<TextBlock>("SafeText").Bounds.Width)) cut.Add($"{code}: {text} {line}");
            }
        }
        Strings.Use(before2); c.Shield = AppController.ShieldFor(true, "ir");
        Check("the line about the address fits in every language", cut.Count == 0, string.Join(" | ", cut));
    }
    Check("totals and speeds fit on their cards", Find<UniformGrid>("Traffic").GetVisualDescendants().OfType<TextBlock>().All(t => !t.TextLayout.TextLines.Any(l => l.HasCollapsed)));
    W().Height = 600; await Settle(900); Shot("now-connected-small"); c.Shield = ""; W().Height = 750; await Settle(300);
    await c.DisconnectAsync();
    { // the settings say what the tunnel does, and link to the guide, which is a box in a wide window
        W().View.Open(typeof(SettingsPage)); await Settle();
        var tunnel = Find<Switch>("TunnelSwitch"); var was = tunnel.IsChecked;
        foreach (var on in (bool[])[true, false])
        {
            tunnel.IsChecked = on; tunnel.BringIntoView(); await Settle(300);
            Find<Button>("ShareHow").BringIntoView(); await Settle(200); Shot("tunnel-" + (on ? "on" : "off"));
            Check($"the note about the tunnel fits the switch: {on}", Find<Border>("TunnelOn").IsVisible == on && Find<Border>("TunnelOff").IsVisible == !on);
        }
        tunnel.IsChecked = was; await Settle(100);
        var scroll = Find<ScrollViewer>("Scroller"); var faded = scroll.OpacityMask is Avalonia.Media.LinearGradientBrush { GradientStops: [{ Color.A: 0 }, ..] };
        scroll.Offset = default; await Settle(100);
        Check("what is scrolled away fades at the top, and nothing does at the start", faded && scroll.OpacityMask is null);
        W().Width = 1000; await Settle(300); Press(Find<Button>("ShareHow")); await Settle(800); Shot("share-wide");
        Check("the guide is a box in the middle of a wide window", W().View.Drawer.IsVisible && Math.Abs(Box("DrawerBox").Center.X - 500) < 1 && Box("DrawerBox").Bottom < W().Bounds.Height - 20 && !Find<Border>("Grip").IsVisible, $"{Box("DrawerBox")}");
        W().View.CloseDrawer(); await Settle(500); W().Width = 460; await Settle(300);
    }
    { // a config as a code, and menus
        W().View.Open(typeof(ServersPage)); await Settle();
        var dots = Find<Button>("RowMore"); var menu = (MenuFlyout)dots.Flyout!; menu.ShowAt(dots); await Settle(400); Shot("row-menu");
        Check("the light in a menu is round", menu.Items.OfType<MenuItem>().All(x => x.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_LayoutRoot").CornerRadius == new CornerRadius(9)));
        menu.Hide();
        { // the same on a phone
            var (now, least, touch) = (Strings.Language, W().MinWidth, App.TouchRows()); List<string> small = [];
            App.Current.Styles.Add(touch); (W().MinWidth, W().Width) = (0, 360);
            foreach (var l in Strings.Languages.Select(x => x.Code))
            {
                Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction; await Settle(200);
                if (Box("PageTitle").Width < 0.75 * Find<TextBlock>("PageTitle").Bounds.Width) small.Add($"{l} {Box("PageTitle").Width / Find<TextBlock>("PageTitle").Bounds.Width:0.00}");
                if (l != "fa") continue;
                { // held down
                    var heldRow = ((ServersPage)W().View.Page!).List.GetVisualDescendants().OfType<ListBoxItem>().First(x => x.DataContext is ServerRow); var at = heldRow.TranslatePoint(new Point(heldRow.Bounds.Width / 2, 20), W())!.Value;
                    W().MouseMove(at); W().MouseDown(at, Avalonia.Input.MouseButton.Left); await Settle(250); Shot("phone-held");
                    var behind = heldRow.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(x => x.Name == "PART_ContentPresenter").Background as Avalonia.Media.ISolidColorBrush;
                    Check("a held row shows no square behind it", heldRow.Classes.Contains(":pressed") && behind?.Color.A == 0, $"{behind?.Color} {string.Join(" ", heldRow.Classes)}");
                    W().MouseMove(new Point(180, 5)); W().MouseUp(new Point(180, 5), Avalonia.Input.MouseButton.Left); await Settle(200);
                }
                var phone = Find<Button>("RowMore"); phone.Flyout!.ShowAt(phone); await Settle(400); Shot("phone-menu");
                var rows = ((MenuFlyout)phone.Flyout).Items.OfType<MenuItem>().Select(x => x.Bounds.Height).ToList(); phone.Flyout.Hide();
                Check("menu rows of a phone have a normal height", rows.All(h => h is >= 34 and <= 40), string.Join(",", rows));
            }
            Check("the title of the configs fits on a phone", small.Count == 0, string.Join(" | ", small));
            App.Current.Styles.Remove(touch); (W().MinWidth, W().Width) = (least, 460); Strings.Use(now); W().View.Root.FlowDirection = Strings.Direction; await Settle(300);
        }
        dots = Find<Button>("RowMore"); menu = (MenuFlyout)dots.Flyout!; menu.ShowAt(dots); await Settle(300);
        var item = menu.Items.OfType<MenuItem>().First(x => (string?)x.Header == Strings.Get("shareCode"));
        var shown = (ServerRow)dots.DataContext!;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item)); menu.Hide(); await Settle(800); Shot("share-code");
        var code = Find<SelectableTextBlock>("Code").Text!;
        Press(Find<Button>("CopyCode")); await Settle(200);
        Check("a config is shared as a code", code == ShareCode.Create(shown.Item.Server) && ShareLink.ToLink(ShareLink.ParseMany(code).Single()) == ShareLink.ToLink(shown.Item.Server), code);
        W().View.CloseDrawer(); await Settle(600);
        var many = c.Servers.Count; await c.DeleteAsync(shown.Item); await c.ImportAsync(code); await Settle(500);
        Check("another user adds it with paste", c.Servers.Count == many && c.Data.Servers[0].Name == shown.Item.Server.Name);
        W().View.Open(typeof(HomePage)); await Settle(300);
    }
    { // eight letters, with a stand-in for the server
        var keep = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(); var at = $"http://127.0.0.1:{CoreProcess.FreePorts(1)[0]}/";
        using var web = new System.Net.HttpListener(); web.Prefixes.Add(at); web.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var x = await web.GetContextAsync();
                var f = System.Text.Json.JsonDocument.Parse(x.Request.InputStream).RootElement; string F(string name) => f.GetProperty(name).GetString()!; string answer;
                switch (x.Request.Url!.Segments[^1])
                {
                    case "save_code": keep[F("id")] = F("data"); answer = "\"ok\""; break;
                    case "read_code": answer = keep.TryGetValue(F("id"), out var d) ? $"{{\"state\":\"ok\",\"data\":\"{d}\"}}" : "{\"state\":\"missing\"}"; break;
                    default: answer = F("password") == "correct horse" ? $"{{\"state\":\"ok\",\"all\":12840,\"month\":5210,\"week\":2304,\"today\":812,\"mac\":640,\"windows\":1720,\"android\":2850,\"days\":[{string.Join(',', Enumerable.Range(0, 30).Select(n => 300 + n * 17 + n % 7 * 25))}]}}" : "{\"state\":\"wrong\"}"; break;
                }
                x.Response.OutputStream.Write(System.Text.Encoding.ASCII.GetBytes(answer));
                x.Response.Close();
            }
        });
        (var lang, UsageCount.Address) = (Strings.Language, at); Strings.Use("fa"); W().View.Root.FlowDirection = Strings.Direction;
        W().View.Open(typeof(ServersPage)); await Settle();
        async Task<string> Share()
        {
            var dots = Find<Button>("RowMore"); var menu = (MenuFlyout)dots.Flyout!; menu.ShowAt(dots); await Settle(300);
            var item = menu.Items.OfType<MenuItem>().First(x => (string?)x.Header == Strings.Get("shareCode")); item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item)); menu.Hide(); await Settle(700); for (var n = 0; n < 40 && !Find<Button>("CopyCode").IsEnabled; n++) await Settle(100);
            return Find<SelectableTextBlock>("Code").Text!;
        }
        var shared = ((ServerRow)Find<Button>("RowMore").DataContext!).Item; var link = ShareLink.ToLink(shared.Server);
        var eight = await Share(); Shot("short-code");
        Check("a config is shared as eight letters", ShortCode.Clean(eight) is not null && eight.Length == 9 && Find<Button>("CopyCode").IsEnabled, eight);
        W().View.CloseDrawer(); await Settle(500); await c.DeleteAsync(shared); await Settle(300);
        var enter = ((ServersPage)W().View.Page!).CodeItem;
        Check("codes can be entered", enter.IsVisible); enter.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, enter)); await Settle(700);
        Find<TextBox>("CodeBox").Text = "2222-2222"; Press(W().View.SheetOk); await Settle(1000); Shot("enter-code");
        Check("a wrong code is explained", W().View.Sheet.IsVisible && Find<TextBlock>("CodeError").Text == Strings.Get("codeNotFound"));
        var typed = Find<TextBox>("CodeBox"); typed.Text = ""; typed.Focus(); await Settle(100);
        foreach (var letter in eight.Replace("-", "").ToLowerInvariant()) { W().KeyTextInput(letter.ToString()); await Settle(20); }
        Shot("typed-code"); Check("capital letters and the dash come by themselves", typed.Text == eight && typed.CaretIndex == 9, typed.Text);
        Press(W().View.SheetOk); await Settle(1000);
        Check("the right one adds the config", !W().View.Sheet.IsVisible && ShareLink.ToLink(c.Data.Servers[0]) == link);
        { // the number of users, for the owner
            W().View.Open(typeof(SettingsPage)); await Settle(300); var owner = (SettingsPage)W().View.Page!; owner.Scroller.ScrollToEnd(); await Settle(300);
            Check("the number of users is hidden from others", !owner.UsersRow.IsVisible);
            var at0 = owner.About.TranslatePoint(new(60, owner.About.Bounds.Height / 2), W())!.Value;
            for (var n = 0; n < 5; n++) { W().MouseDown(at0, Avalonia.Input.MouseButton.Left); W().MouseUp(at0, Avalonia.Input.MouseButton.Left); await Settle(60); }
            await Settle(700); Check("five taps ask for the password", W().View.Sheet.IsVisible);
            Find<TextBox>("UsersPassword").Text = "wrong"; Press(W().View.SheetOk); await Settle(900); Shot("users-password");
            Check("a wrong password is explained", W().View.Sheet.IsVisible && Find<TextBlock>("UsersError").Text == Strings.Get("usersWrong"));
            Find<TextBox>("UsersPassword").Text = "correct horse"; Press(W().View.SheetOk); await Settle(1200); Shot("users");
            Check("the right one shows the numbers", W().View.Drawer.IsVisible && Find<TextBlock>("All").Text == "12,840" && owner.UsersRow.IsVisible && new DataStore(data).Load().UsersPassword == "correct horse");
            W().View.CloseDrawer(); await Settle(600); Press(owner.UsersButton); await Settle(1000);
            Check("then they open with one press", W().View.Drawer.IsVisible && Find<TextBlock>("Today").Text == "812");
            Press(Find<Button>("Forget")); await Settle(700);
            Check("and can be hidden again", !owner.UsersRow.IsVisible && new DataStore(data).Load().UsersPassword is null);
            W().View.Open(typeof(ServersPage)); await Settle(400);
        }
        web.Stop(); var instead = await Share(); Shot("long-code");
        Check("without the server the long code is given", instead.StartsWith("v2go-") && Find<TextBlock>("CodeHint").Text == Strings.Get("shareCodeHint"), instead);
        W().View.CloseDrawer(); await Settle(500); UsageCount.Address = ""; Strings.Use(lang); W().View.Root.FlowDirection = Strings.Direction; W().View.Open(typeof(HomePage)); await Settle(300);
    }
    W().Close(); App.Current.ShowWindow(); await Settle(300);
    Check("window opens again after closing", W().IsVisible);
    // The first run asks for the language.
    (c.Settings.Language, c.Data.Servers, c.Data.Subscriptions) = ("", [], []);
    c.Relocalize();
    W().Close(); App.Current.ShowWindow(); await Settle();
    var welcome = W().View.Page as WelcomePage;
    Check("first run asks for the language", welcome is not null && !W().View.Bar.IsVisible && welcome.List.SelectedItem is LanguageChoice first && first.Code == Strings.Language); Shot("welcome");
    W().View.Open(typeof(HomePage));
    Check("which can't be passed over", W().View.Page == welcome);
    welcome!.List.SelectedIndex = 6; await Settle(300); Shot("welcome-fa");
    Check("its texts follow the choice", Strings.Language == "fa" && (string)welcome.Continue.Content! == Strings.Get("continue") && welcome.Heading.Text == "زبان خود را انتخاب کنید");
    (W().Width, W().Height) = (460, 600); await Settle(300); Shot("welcome-small"); (W().Width, W().Height) = (460, 750);
    Press(welcome.Continue); await Settle();
    Check("then the app opens in it", W().View.Page is HomePage && W().View.Bar.IsVisible && new DataStore(data).Load().Settings.Language == "fa" && W().View.Root.FlowDirection == Avalonia.Media.FlowDirection.RightToLeft); Shot("welcome-done");
    Check("without a config there is one white add button", Find<Button>("AddFirst").IsVisible && !Find<ItemsControl>("Quick").IsVisible);
    Press(Find<Button>("AddFirst")); await Settle(300);
    Check("which opens the configs", W().View.Page is ServersPage); Shot("no-configs"); W().View.Open(typeof(HomePage)); await Settle(300);
    W().Close(); App.Current.ShowWindow(); await Settle(300);
    Check("and it isn't asked again", W().View.Page is HomePage);
    List<string> Cards() => [.. Find<ItemsControl>("Quick").Items.Cast<QuickCard>().Select(x => x.Name)];
    await c.ImportAsync(links[0]); await Settle(300);
    Check("the add button leaves with the first config", !Find<Button>("AddFirst").IsVisible && Find<ItemsControl>("Quick").IsVisible);
    Check("a single config gets a card", Cards().SequenceEqual(["Germany 1", Strings.Get("addConfig")]), string.Join(", ", Cards())); Shot("one-config");
    await c.SaveServerAsync(ShareLink.ParseMany(links[1])[0]); await Settle(300);
    Check("and so does one added by hand", c.Selected?.Name == "Netherlands" && Cards().SequenceEqual([Strings.Get("viewFastest"), "Netherlands", "Germany 1"]), string.Join(", ", Cards()));
    // With a long list, what was just added is on top, whatever was on the screen.
    await c.ImportAsync(string.Join('\n', Enumerable.Range(1, 200).Select(i => $"trojan://pw{i}@127.0.0.1:9#Many {i}")));
    c.Data.Subscriptions.Add(new Subscription { Name = "Long", Url = "https://example.com/long", UpdatedAt = DateTimeOffset.Now });
    SubscriptionService.Merge(c.Data, c.Data.Subscriptions[^1], [.. ShareLink.ParseMany("trojan://pw@127.0.0.1:9#From sub").Select(s => s with { SubscriptionId = c.Data.Subscriptions[^1].Id })]);
    W().View.Open(typeof(ServersPage)); await Settle();
    var list = (ServersPage)W().View.Page!;
    list.Search.Text = "Many"; await Settle(200);
    list.List.ScrollIntoView(150); await Settle(200);
    await W().Clipboard!.SetTextAsync("trojan://new@127.0.0.1:9#Just added"); list.PasteNow(); await Settle();
    var top = list.List.Items.Take(2).ToList();
    Check("what was added last is on top and in view", top[0] is ServerGroup { Subscription: null } && top[1] is ServerRow { Item.Name: "Just added" } && list.Search.Text == "" && list.List.ContainerFromIndex(1) is { } topRow
        && topRow.TranslatePoint(default, list.List)!.Value.Y is >= 0 and < 200 && c.Groups[1].Subscription?.Name == "Long", c.Servers[0].Name); Shot("newest");
    await InsideWarpAsync();
    await TvNoticeAsync();
#if !MACOS
    Check("system proxy restored", ProxyState() == proxyBefore, ProxyState());
#endif
    // Another config can be reached through WARP. What can't be done that way must not go out directly.
    async Task InsideWarpAsync()
    {
        var was = Strings.Language; List<string> bad = [];
        await c.DisconnectAsync(); (c.Data.Servers, c.Data.WarpId, c.Settings.InsideWarp) = ([], null, false); c.Relocalize();
        await c.ImportAsync("vless://b831381d-6324-4d53-ad4f-8cda48b30811@127.0.0.1:9?encryption=none&type=tcp#Far");
        foreach (var l in Strings.Languages.Select(x => x.Code).Append("fa"))
        {
            Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction; W().View.Open(typeof(HomePage)); await Settle(60); W().View.Open(typeof(SettingsPage)); await Settle(250);
            var page = (SettingsPage)W().View.Page!; page.InsideRow.BringIntoView(); await Settle(100); page.Scroller.Offset += new Vector(0, 260); await Settle(150);
            if (l is "fa" or "en") Shot("inside-" + l);
            if (page.InsideRow.Title != Strings.Get("insideWarp") || page.InsideRow.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && t.TextLayout.Width > t.Bounds.Width + 1) || Box("InsideSwitch").Intersects(new Rect(0, 0, 1, 1))) bad.Add(l);
        }
        Check("the switch for going inside WARP fits in every language", bad.Count == 0, string.Join(" ", bad));
        var settings = (SettingsPage)W().View.Page!;
        settings.InsideSwitch.IsChecked = true; Press(settings.InsideSwitch); await Settle(700);
        Check("without WARP it goes back and offers to make one", !c.Settings.InsideWarp && settings.InsideSwitch.IsChecked == false && Find<TextBlock>("SheetTitle").Text == Strings.Get("insideWarp") && (string)Find<Button>("SheetOk").Content! == Strings.Get("freeWarp")); Shot("inside-ask");
        Press(Find<Button>("SheetOk")); await Settle(900);
        Check("which leads to the free WARP", W().View.Page is ServersPage && Find<TextBlock>("SheetTitle").Text == Strings.Get("freeWarp") && Find<TextBlock>("WarpAbout").IsEffectivelyVisible);
        W().KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await Settle(600);
        c.Settings.InsideWarp = true; notices.Clear();
        await c.ConnectAsync(false); await Settle(200);
        Check("and nothing connects directly when WARP is missing", !c.IsConnected && notices.Any(n => n.Contains(Strings.Get("insideNoWarp"))), string.Join(" | ", notices));
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var far = c.Servers[0];
        await c.ImportAsync($"masque://{Uri.EscapeDataString(Convert.ToBase64String(key.ExportECPrivateKey()))}@127.0.0.1:9?publickey={Uri.EscapeDataString(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))}&address=172.16.0.2#WARP");
        far = c.Servers.First(s => s.Name == "Far"); await c.SelectAsync(far);
        int Helpers() => System.Diagnostics.Process.GetProcessesByName("masque").Length; var before = Helpers();
        await c.ConnectAsync(false); await Settle(400);
        Check("with one, WARP runs beside the connection", c.IsConnected && Helpers() == before + 1, $"{c.StatusText} {Helpers()} {string.Join(" | ", notices)}");
        await c.DisconnectAsync(); await Settle(300);
        Check("and ends with it", !c.IsConnected && Helpers() == before);
        await c.PingAsync(c.Servers); await Settle(200);
        Check("the ping goes the same way and leaves nothing behind", far.Failed && !far.IsTesting && Helpers() == before);
        await c.ImportAsync("vless://b831381d-6324-4d53-ad4f-8cda48b30811@127.0.0.1:9?encryption=none&type=kcp#Kcp"); await c.SelectAsync(c.Servers.First(s => s.Name == "Kcp")); notices.Clear();
        await c.ConnectAsync(false); await Settle(200);
        Check("what can't go inside is refused", !c.IsConnected && notices.Any(n => n.Contains(Strings.Get("insideCant"))), string.Join(" | ", notices));
        c.Settings.InsideWarp = false; await c.SelectAsync(c.Servers.First(s => s.Name == "WARP")); await c.ConnectAsync(false); await Settle(200); c.Settings.InsideWarp = true;
        Check("WARP alone promises no other country", AppController.ShieldFor(true, "", true) == Strings.Get("ipWarp") && AppController.ShieldFor(true, "") == Strings.Get("ipHidden") && c.IsConnected);
        await c.DisconnectAsync(); c.Settings.InsideWarp = false; Strings.Use(was); W().View.Root.FlowDirection = Strings.Direction; W().View.Open(typeof(HomePage)); await Settle(300);
    }

    // The free WARP says first what it is, and only then makes an account.
    async Task FreeWarpAsync()
    {
        var was = Strings.Language; List<string> bad = []; W().View.Open(typeof(ServersPage)); await Settle(300);
        foreach (var l in Strings.Languages.Select(x => x.Code))
        {
            Strings.Use(l); W().View.Root.FlowDirection = Strings.Direction;
            ((ServersPage)W().View.Page!).WarpItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Settle(700);
            if (l is "en" or "fa") Shot("warp-" + l);
            if (Find<TextBlock>("WarpAbout").Text != Strings.Get("warpAbout") || !Find<TextBlock>("WarpAbout").Text!.Contains("\n\n") || Box("SheetOk").Bottom > W().Bounds.Height || Find<ScrollViewer>("SheetScroll") is var sc && sc.Extent.Height > sc.Viewport.Height + 1 || c.OwnWarp is not null) bad.Add($"{l} {Find<TextBlock>("WarpAbout").Text![..12]} {Box("SheetOk")} {Find<ScrollViewer>("SheetScroll").Extent} {Find<ScrollViewer>("SheetScroll").Viewport}");
            W().KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await Settle(l is "en" or "fa" ? 600 : 400);
        }
        Strings.Use(was); W().View.Root.FlowDirection = Strings.Direction;
        Check("free WARP explains itself first, in every language", bad.Count == 0 && !W().View.Drawer.IsVisible, string.Join(" ", bad));
        ((ServersPage)W().View.Page!).WarpItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Settle(600);
        Press(Find<Button>("SheetOk")); await Settle(600); for (var i = 0; i < 40 && Find<TextBlock>("WarpStatus").Text != Strings.Get("warpNoAccount"); i++) await Settle(200);
        Check("and says so when Cloudflare can't be reached", Find<TextBlock>("WarpStatus").Text == Strings.Get("warpNoAccount") && !Find<Button>("WarpConnect").IsVisible && c.OwnWarp is null); Shot("warp-failed");
        W().View.CloseDrawer(); await Settle(500);
    }

    // On a television the notice of a newer version is reached and closed with the remote control.
    async Task TvNoticeAsync()
    {
        Look.Tv = true; W().Close(); App.Current.ShowWindow(); (W().MinWidth, W().MinHeight, W().Width, W().Height) = (0, 0, 960, 540); c.NewVersion = "9.1.0"; Avalonia.Input.XYFocus.SetNavigationModes(W(), Avalonia.Input.XYFocusNavigationModes.Enabled); await Settle(900);
        void Key(Avalonia.Input.PhysicalKey k) { W().KeyPressQwerty(k, Avalonia.Input.RawInputModifiers.None); W().KeyReleaseQwerty(k, Avalonia.Input.RawInputModifiers.None); }
        string? At() => W().FocusManager!.GetFocusedElement() is Control at ? at.Name ?? $"{at.GetType().Name}{at.TranslatePoint(default, W())}" : null;
        List<string?> way = [At()]; Shot("update-tv");
        var side = W().View.Root.FlowDirection == Avalonia.Media.FlowDirection.RightToLeft ? Avalonia.Input.PhysicalKey.ArrowLeft : Avalonia.Input.PhysicalKey.ArrowRight;
        foreach (var k in (Avalonia.Input.PhysicalKey[])[side, Avalonia.Input.PhysicalKey.ArrowUp, Avalonia.Input.PhysicalKey.ArrowUp, side]) { if (way[^1] == "UpdateClose") break; Key(k); await Settle(200); way.Add(At()); }
        if (way[^1] == "UpdateClose") { Key(Avalonia.Input.PhysicalKey.Enter); await Settle(400); }
        Check("the remote control reaches the notice of a newer version, and goes on from it", way.Contains("UpdateGet") && c.NewVersion is null && At() == "Connect" && c.Data.Update.Closed == "9.1.0", string.Join(" ", way) + " " + At());
        Look.Tv = false; W().Close(); App.Current.ShowWindow(); await Settle(300);
    }
}
