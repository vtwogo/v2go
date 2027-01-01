using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using V2Go.Core;
using Avalonia.Threading;
using ImageSource = Avalonia.Media.IImage;

namespace V2Go.App.Services;

public enum ConnectionState { Disconnected, Connecting, Connected }

public sealed partial class ServerItem(Server server) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name), nameof(Flag), nameof(Subtitle), nameof(Warning), nameof(IsSupported))]
    public partial Server Server { get; set; } = server;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LatencyText), nameof(LatencySuffix), nameof(LatencyLevel))] public partial int? Latency { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LatencyText), nameof(LatencySuffix), nameof(LatencyLevel))] public partial bool Failed { get; set; }
    [ObservableProperty] public partial bool IsTesting { get; set; }

    public ServerGroup Group { get; set; } = null!;
    /// <summary>This server is the one in use, or being connected to.</summary>
    [ObservableProperty] public partial bool IsActive { get; set; }

    public string Name => Country.WithoutFlag(Server.Name);
    public ImageSource? Flag => Flags.For(Server.Name);
    public bool IsSupported => Server.IsSupported;
    public string? Warning => IsSupported ? null : Strings.Why(Server.Unsupported);
    public string Subtitle
    {
        get
        {
            var parts = new List<string> { Server.Protocol switch { ProxyProtocol.Vmess => "VMess", ProxyProtocol.Vless => "VLESS", ProxyProtocol.WireGuard => Server.IsWarp ? "WARP" : "WireGuard", ProxyProtocol.Dnstt => "DNSTT", ProxyProtocol.Masque => "WARP", var p => p.ToString() } };
            if (Server.Protocol == ProxyProtocol.Dnstt) { if (Server.Mode != "") parts.Add(Server.Mode switch { "ssh" => "SSH", "socks" => "SOCKS", _ => "Shadowsocks" }); }
            else if (Server.Protocol is not (ProxyProtocol.Hysteria2 or ProxyProtocol.Shadowsocks or ProxyProtocol.WireGuard)) parts.Add(Server.Protocol == ProxyProtocol.Masque ? "HTTP/2" : Server.Network.ToUpperInvariant());
            if (Server.Reality) parts.Add("REALITY"); else if (Server.Tls) parts.Add("TLS");
            if (Server.Flow != "") parts.Add("Vision");
            return string.Join(" · ", parts);
        }
    }
    public string LatencyText => Failed ? Strings.Get("timeout") : Latency is { } ms ? Strings.Get("ms", ms) : "";
    /// <summary>Continues the subtitle.</summary>
    public string LatencySuffix => LatencyText == "" ? "" : "  |  " + LatencyText;
    public string LatencyLevel => Failed ? "Bad" : Latency switch { null => "None", < 600 => "Good", _ => "Fair" };
}

public sealed partial class ServerGroup(Subscription? subscription) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name), nameof(Details), nameof(IsWaiting))] public partial Subscription? Subscription { get; set; } = subscription;
    [ObservableProperty] public partial bool IsUpdating { get; set; }
    public bool IsSubscription => Subscription is not null;
    public string Name => Subscription is null ? Strings.Get("myServers") : Subscription.Name != "" ? Subscription.Name : new Uri(Subscription.Url).Host;
    /// <summary>Its servers have never been received.</summary>
    public bool IsWaiting => Subscription is { UpdatedAt: null };
    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (IsWaiting) parts.Add(Strings.Get("subWaiting"));
            if (Subscription is { UsedBytes: { } used, TotalBytes: { } total }) parts.Add(Strings.Get("used", Strings.Bytes(used), Strings.Bytes(total)));
            if (Subscription?.ExpiresAt is { } end)
                parts.Add(end < DateTimeOffset.Now ? Strings.Get("expired") : Strings.Get("daysLeft", (int)Math.Ceiling((end - DateTimeOffset.Now).TotalDays)));
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>All app state and actions. Lives on the UI thread.</summary>
public sealed partial class AppController : ObservableObject
{
    readonly DataStore _store;
    readonly SystemProxy _proxy;
    readonly LatencyTester _tester;
    readonly string _coreDirectory = Ui.CoreDirectory;
    readonly SemaphoreSlim _switching = new(1, 1);
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _logFlush = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly ConcurrentQueue<string> _pendingLogs = new();
    CoreProcess? _core;
    StatsClient? _stats;
    CancellationTokenSource? _testing;
    (long Up, long Down) _lastTraffic;
    DateTime _connectedAt, _nextCount;
    ITunnel? _tunnel;
    /// <summary>Set while the full tunnel is on.</summary>
    TunnelBypass? _bypass;

    /// <summary>WARP, when it carries the connection to another server.</summary>
    sealed record Carrier(CoreProcess Core, string ServerId, int Socks, int Http);
    Carrier? _carrier;
    int _networkChange;
    int _settingsChange;
    string _connectedWith = "";
    int _activeHttpPort;
    LanShare? _share;
    (int Http, int Socks) _guestPorts;
    /// <summary>Seconds without an answer from the server until it is asked whether it is still there. Longer each time it was, so that an idle phone can rest.</summary>
    public static int Patience { get; set; } = 30;
    int _quiet, _patience, _heard;
    bool _asking;
    DateTime _askedAt, _heardAt;

    public AppData Data { get; }
    public AppSettings Settings => Data.Settings;
    public ObservableCollection<ServerItem> Servers { get; } = [];
    public ObservableCollection<string> Logs { get; } = [];
    /// <summary>All groups, including subscriptions without servers.</summary>
    public IReadOnlyList<ServerGroup> Groups { get; private set; } = [];
    /// <summary>Bytes per second during the last minute, for the graphs.</summary>
    public List<(long Down, long Up)> Speeds { get; } = [];
    public event Action? SpeedsChanged;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsConnected), nameof(IsBusy))] public partial ConnectionState State { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string DurationText { get; set; } = "";
    [ObservableProperty] public partial string DownloadSpeed { get; set; } = "";
    [ObservableProperty] public partial string UploadSpeed { get; set; } = "";
    [ObservableProperty] public partial string DownloadTotal { get; set; } = "";
    [ObservableProperty] public partial string UploadTotal { get; set; } = "";
    [ObservableProperty] public partial ServerItem? Selected { get; set; }
    /// <summary>What the connection hides, once the server has answered. Empty when that can't be promised.</summary>
    [ObservableProperty] public partial string Shield { get; set; } = "";
    /// <summary>Connected, but the server does not answer.</summary>
    [ObservableProperty] public partial bool IsTrouble { get; set; }
    /// <summary>Settings were changed that the running connection does not use yet.</summary>

    /// <summary>Port of the shared connection, or 0 while it is not shared.</summary>
    [ObservableProperty] public partial int SharePort { get; set; }
    /// <summary>The user has turned sharing on, and it works.</summary>
    public event Action? Shared;
    public int ShareDevices => _share?.Devices ?? 0;

    /// <summary>The number of a newer version to tell about, or null.</summary>
    [ObservableProperty] public partial string? NewVersion { get; set; }

    public bool IsConnected => State == ConnectionState.Connected;
    public bool IsBusy => State == ConnectionState.Connecting;

    /// <summary>Title, message, whether it is an error.</summary>
    public event Action<string, string, bool>? Notified;

    public AppController(string dataDirectory)
    {
        _store = new(dataDirectory);
        _proxy = new(dataDirectory);
        _tester = new(_coreDirectory, ChildProcessJob.Add);
        Data = _store.Load();
        Strings.Use(Settings.Language);
        _proxy.Restore();
        RefreshServers();
        ResetTraffic();
        StatusText = Strings.Get("tapToConnect");
        NewVersion = UpdateCheck.News(Data);
        _tick.Tick += async (_, _) => await UpdateTrafficAsync();
        _logFlush.Tick += (_, _) => FlushLogs();
        _logFlush.Start();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => Ui.Post(() => _ = FollowNetworkAsync());
    }

    public void Notify(string title, string message = "", bool error = false) => Notified?.Invoke(title, message, error);
    /// <summary>Nothing has been chosen or added yet.</summary>
    public bool IsFirstRun => Settings.Language == "" && Data.Servers.Count == 0 && Data.Subscriptions.Count == 0;
    public void Save() => _store.Save(Data);

    /// <summary>Re-creates translated text after a language change.</summary>
    public void Relocalize()
    {
        Strings.Use(Settings.Language);
        RefreshServers();
        StatusText = Strings.Get(IsConnected ? "connected" : "tapToConnect");
    }

    // ---- Servers ----

    partial void OnStateChanged(ConnectionState value) => MarkActive();
    partial void OnSelectedChanged(ServerItem? value) => MarkActive();
    void MarkActive() { foreach (var s in Servers) s.IsActive = s == Selected && State != ConnectionState.Disconnected; }

    /// <summary>The button on a server: connects to it, or disconnects if it is in use.</summary>
    public async Task ToggleAsync(ServerItem item)
    {
        if (item.IsActive) { await DisconnectAsync(); return; }
        if (State != ConnectionState.Disconnected) await DisconnectAsync();
        MarkSelected(item);
        await ConnectAsync(false);
    }

    void RefreshServers()
    {
        var old = Servers.ToDictionary(s => s.Server.Id);
        var groups = new List<ServerGroup> { new(null) };
        groups.AddRange(Data.Subscriptions.Select(s => new ServerGroup(s)));
        // What was added last is saved first, and its group is shown first.
        groups = [.. groups.OrderBy(g => Data.Servers.FindIndex(s => s.SubscriptionId == g.Subscription?.Id))];
        Groups = groups;
        Servers.Clear();
        foreach (var group in groups)
            foreach (var server in Data.Servers.Where(s => s.SubscriptionId == group.Subscription?.Id))
            {
                var item = new ServerItem(server) { Group = group, IsSelected = server.Id == Data.SelectedServerId };
                if (old.TryGetValue(server.Id, out var o)) { item.Latency = o.Latency; item.Failed = o.Failed; }
                Servers.Add(item);
            }
        Selected = Servers.FirstOrDefault(s => s.IsSelected);
        if (Selected is null && Servers.FirstOrDefault(s => s.IsSupported) is { } first) MarkSelected(first);
    }

    void MarkSelected(ServerItem item)
    {
        foreach (var s in Servers) s.IsSelected = s == item;
        Selected = item;
        Data.SelectedServerId = item.Server.Id;
        Save();
    }

    public async Task SelectAsync(ServerItem item)
    {
        if (!item.IsSupported) { Notify(Strings.Get("unsupported"), item.Warning!, true); return; }
        if (item == Selected && !IsConnected) return;
        var changed = item != Selected;
        MarkSelected(item);
        if (changed && IsConnected) await ReconnectAsync();
    }

    /// <summary>Imports links, a subscription address or raw subscription content. Returns false if nothing was recognised.</summary>
    public async Task<bool> ImportAsync(string text)
    {
        var servers = ShareLink.ParseMany(text);
        if (servers.Count == 0)
        {
            if (!SubscriptionService.IsSubscriptionUrl(text)) return false;
            await AddSubscriptionAsync("", text.Trim());
            return true;
        }
        var known = Data.Servers.Where(s => s.SubscriptionId is null).Select(ShareLink.ToLink).ToHashSet();
        var fresh = servers.Where(s => known.Add(ShareLink.ToLink(s))).ToList();
        if (fresh.Count == 0) { Notify(Strings.Get("alreadyExists")); return true; }
        Data.Servers.InsertRange(0, fresh);
        RefreshServers();
        if (fresh.Find(s => s.IsSupported) is { } first && !IsConnected) MarkSelected(Servers.First(i => i.Server.Id == first.Id));
        Save();
        Notify(Strings.Get("imported", fresh.Count));
        return true;
    }

    /// <summary>Eight letters for a config; null if the server that keeps it can't be reached, or there is none.</summary>
    public async Task<string?> ShortCodeAsync(Server server)
    {
        try { return ShortCode.Exists ? await ShortCode.CreateAsync(server, IsConnected ? _activeHttpPort : null) : null; }
        catch (HttpRequestException) { return null; }
    }

    /// <summary>Adds the config behind a short code. Returns what went wrong, as the key of a text.</summary>
    public async Task<string?> ImportCodeAsync(string code)
    {
        try { return await ShortCode.OpenAsync(code, IsConnected ? _activeHttpPort : null) is { } text && await ImportAsync(text) ? null : "codeNotFound"; }
        catch (HttpRequestException) { return "codeUnreachable"; }
    }

    /// <summary>The number of users, or why there is none: wrong, busy or unreachable.</summary>
    public async Task<(string State, UserNumbers? Numbers)> UserNumbersAsync(string password)
    {
        try { return await UsageCount.ReadAsync(password, IsConnected ? _activeHttpPort : null); }
        catch (HttpRequestException) { return ("unreachable", null); }
    }

    public async Task SaveServerAsync(Server server)
    {
        var i = Data.Servers.FindIndex(s => s.Id == server.Id);
        if (i >= 0) Data.Servers[i] = server; else Data.Servers.Insert(0, server);
        RefreshServers();
        if (i < 0 && !IsConnected && Servers.First(s => s.Server.Id == server.Id) is { IsSupported: true } added) MarkSelected(added);
        Save();
        if (IsConnected && (Selected?.Server.Id == server.Id || _carrier?.ServerId == server.Id)) await ReconnectAsync();
    }

    public async Task DeleteAsync(ServerItem item)
    {
        if (item == Selected || _carrier?.ServerId == item.Server.Id) await DisconnectAsync();
        Data.Servers.RemoveAll(s => s.Id == item.Server.Id);
        RefreshServers();
        Save();
    }

    // ---- Subscriptions ----

    public async Task AddSubscriptionAsync(string name, string url)
    {
        if (Data.Subscriptions.Find(s => s.Url == url) is { } existing) { await UpdateAsync(existing); return; }
        await UpdateAsync(new Subscription { Name = name, Url = url });
    }

    /// <summary>Changes a subscription's name or address. Its configs stay until the new address has answered.</summary>
    public async Task EditSubscriptionAsync(Subscription sub, string name, string url)
    {
        var i = Data.Subscriptions.FindIndex(s => s.Id == sub.Id);
        if (i < 0) return;
        var before = Data.Subscriptions[i];
        if (Data.Subscriptions.Any(s => s.Id != sub.Id && s.Url == url)) { Notify(Strings.Get("subExists"), error: true); return; }
        var after = Data.Subscriptions[i] = before with { Name = name, Url = url };
        RefreshServers();
        Save();
        if (url != before.Url || name == "" || after.UpdatedAt is null) await UpdateAsync(after);
    }

    public async Task UpdateAllAsync()
    {
        foreach (var sub in Data.Subscriptions.ToList()) await UpdateAsync(sub);
    }

    public async Task UpdateAsync(Subscription sub)
    {
        var group = Groups.FirstOrDefault(g => g.Subscription?.Id == sub.Id);
        if (group is not null) group.IsUpdating = true;
        var isNew = Data.Subscriptions.All(s => s.Id != sub.Id);
        try
        {
            var before = Selected?.Server;
            var (updated, servers) = await SubscriptionService.FetchAsync(sub, IsConnected ? _activeHttpPort : null, _bypass is { Interface: not "" } b ? b.Interface : null);
            if (!isNew)
            {
                // It may have been changed or deleted in the meantime.
                if (Data.Subscriptions.Find(s => s.Id == sub.Id) is not { } now || now.Url != sub.Url) return;
                if (now.Name != "") updated = updated with { Name = now.Name };
            }
            SubscriptionService.Merge(Data, updated, servers);
            RefreshServers();
            Save();
            Notify(Strings.Get("subUpdated"), $"{updated.Name}: {Strings.Get("imported", servers.Count)}");
            // Its name may only say how much traffic is left.
            if (IsConnected && before?.SubscriptionId == sub.Id && Selected?.Server is { } after && after with { Name = "", SourceLink = null } != before with { Name = "", SourceLink = null }) await ReconnectAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException or UriFormatException or InvalidOperationException or NotSupportedException)
        {
            if (!isNew && Data.Subscriptions.Find(s => s.Id == sub.Id)?.Url != sub.Url) return;
            var reason = e is TaskCanceledException ? Strings.Get("noReply") : e.Message;
            // Another VPN may not reach the address either, and its tunnel is not ours to go past.
            var otherVpn = _bypass is null && e is HttpRequestException or TaskCanceledException && await Task.Run(SystemTunnel.OtherVpn);
            // Keep a new one, so that it only takes another try once its address can be reached.
            if (e is (HttpRequestException or TaskCanceledException) && Data.Subscriptions.All(s => s.Id != sub.Id))
            {
                Data.Subscriptions.Add(sub);
                RefreshServers();
                Save();
                Notify(Strings.Get("subSaved"), reason + " " + Strings.Get(otherVpn ? "subOtherVpn" : "subSavedHint"), true);
                return;
            }
            Notify(Strings.Get("subFailed", sub.Name != "" ? sub.Name : new Uri(sub.Url).Host), otherVpn ? reason + " " + Strings.Get("subOtherVpn") : reason, true);
        }
        finally { if (group is not null) group.IsUpdating = false; }
    }

    public async Task DeleteSubscriptionAsync(Subscription sub)
    {
        if (Selected?.Server.SubscriptionId == sub.Id) await DisconnectAsync();
        Data.Subscriptions.RemoveAll(s => s.Id == sub.Id);
        Data.Servers.RemoveAll(s => s.SubscriptionId == sub.Id);
        RefreshServers();
        Save();
    }

    // ---- WARP ----

    /// <summary>The config with this device's own free account, or null.</summary>
    public Server? OwnWarp => Data.Servers.Find(s => s.Id == Data.WarpId && s.IsWarp);

    /// <summary>
    /// Makes the free account if there is none yet, and looks for a way that works on this network: first WireGuard, which is faster, and where that is
    /// cut off, HTTP/2. Returns what went wrong, as the key of a text.
    /// </summary>
    /// <param name="step">Called with the key of a text about what is being done.</param>
    public async Task<string?> GetWarpAsync(Action<string> step)
    {
        if (IsConnected && (Selected?.Server.Id == Data.WarpId || _carrier?.ServerId == Data.WarpId)) await DisconnectAsync(); // an account has only one connection at a time
        async Task<Server?> MakeAsync(Func<Task<Server>> make)
        {
            step("warpMaking");
            try
            {
                var fresh = await Task.Run(make);
                if (OwnWarp is { } old) fresh = fresh with { Id = old.Id, Name = old.Name };
                Data.WarpId = fresh.Id;
                await SaveServerAsync(fresh); // at once, so that a second try makes no second account
                return fresh;
            }
            catch (Exception e) when (e is HttpRequestException or CoreException or IOException or System.ComponentModel.Win32Exception) { return null; }
        }
        async Task<bool> FindAsync(Server own)
        {
            step("warpFinding");
            (Server Server, int Delay)? best;
            try { best = await Task.Run(() => Warp.FindAsync(_tester, own, Settings.TestUrl, _bypass)); }
            catch (Exception e) when (e is CoreException or IOException or System.ComponentModel.Win32Exception) { return false; }
            if (best is not { } place) return false;
            if (OwnWarp is not { } now) return true; // deleted meanwhile
            var found = now with { Address = place.Server.Address, Port = place.Server.Port, Sni = place.Server.Sni };
            if (found != now) await SaveServerAsync(found with { SourceLink = null });
            if (Servers.FirstOrDefault(s => s.Server.Id == Data.WarpId) is { } item) (item.Latency, item.Failed) = (place.Delay, false);
            return true;
        }

        int? port = IsConnected ? _activeHttpPort : null;
        var own = OwnWarp ?? await MakeAsync(() => Warp.CreateAsync(_coreDirectory, port));
        if (own is not null && await FindAsync(own)) return null;
        if (own is { Protocol: ProxyProtocol.Masque }) return "warpNoAnswer";
        if (await MakeAsync(() => Warp.CreateForHttpAsync(port, direct: own is not null)) is not { } other) return own is null ? "warpNoAccount" : "warpNoAnswer";
        return await FindAsync(other) ? null : "warpNoAnswer";
    }

    // ---- Latency ----

    public async Task PingAsync(IEnumerable<ServerItem> items)
    {
        _testing?.Cancel();
        var cts = _testing = new();
        var targets = items.Where(i => i.IsSupported).ToDictionary(i => i.Server.Id);
        foreach (var i in targets.Values) { i.IsTesting = true; i.Failed = false; i.Latency = null; }
        // A second connection with the same key would take the answers of the one in use, so that is asked itself.
        if (IsConnected && Selected is { Server.IsAlone: true } used && targets.Remove(used.Server.Id))
        {
            used.Latency = await Task.Run(() => LatencyTester.MeasureAsync(_activeHttpPort, Settings.TestUrl));
            (used.IsTesting, used.Failed) = (false, used.Latency is null);
        }
        void Report(Server s, int? ms) => Ui.Post(() => { var i = targets[s.Id]; i.IsTesting = false; i.Latency = ms; i.Failed = ms is null; });
        if (_carrier is { } warp && targets.TryGetValue(warp.ServerId, out var own))
        {
            targets.Remove(warp.ServerId);
            own.Latency = await Task.Run(() => LatencyTester.MeasureAsync(warp.Http, Settings.TestUrl));
            (own.IsTesting, own.Failed) = (false, own.Latency is null);
        }
        Carrier? passing = null; // only for this test
        try
        {
            List<Server> through = Settings.InsideWarp && AnyWarp is not null ? [.. targets.Values.Select(i => i.Server).Where(s => !s.IsWarp)] : [];
            var rest = targets.Values.Select(i => i.Server).Except(through).ToList();
            await Task.Run(async () =>
            {
                await _tester.TestAsync(rest, Settings.TestUrl, Report, _bypass, null, cts.Token);
                if (through.Count == 0) return;
                // The others as they would be used. While WARP itself is the connection, its own port leads through it.
                int? port = _carrier?.Socks ?? (IsConnected && Selected is { Server.IsWarp: true } ? Settings.SocksPort : null);
                if (port is null) passing = await StartCarrierAsync(AnyWarp!, _bypass);
                await _tester.TestAsync(through, Settings.TestUrl, Report, _bypass, port ?? passing!.Socks, cts.Token);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is CoreException or IOException or System.ComponentModel.Win32Exception) { Notify(Strings.Get("ping"), e.Message, true); }
        if (passing is not null) await passing.Core.DisposeAsync();
        await Ui.DrainAsync(); // let queued results land first
        if (_testing == cts) foreach (var i in targets.Values) i.IsTesting = false;
    }

    // ---- Connection ----

    public Task ToggleAsync() => State == ConnectionState.Disconnected ? ConnectAsync() : DisconnectAsync();

    public async Task ReconnectAsync() { await DisconnectAsync(); await ConnectAsync(false); }

    /// <summary>The settings a running connection was started with. The others do not need a new one.</summary>
    string ConnectionSettings()
    {
        var all = System.Text.Json.JsonSerializer.SerializeToNode(Settings)!.AsObject();
        foreach (var other in (string[])[nameof(AppSettings.Language), nameof(AppSettings.CountUsage), nameof(AppSettings.AutoSelectFastest), nameof(AppSettings.ConnectOnLaunch), nameof(AppSettings.TestUrl), nameof(AppSettings.AllowLan)]) all.Remove(other);
        return all.ToJsonString();
    }

    /// <summary>Connects again if the settings of the running connection have changed.</summary>
    public async Task ApplySettingsAsync()
    {
        UpdateSharing(true);
        var change = ++_settingsChange;
        await Task.Delay(800); // several switches in a row need only one new connection
        await _switching.WaitAsync(); // it may be connecting at the moment
        _switching.Release();
        if (change == _settingsChange && IsConnected && ConnectionSettings() != _connectedWith) await ReconnectAsync();
    }

    /// <summary>Turns sharing with other devices on or off. The connection stays as it is.</summary>
    public void Share(bool on)
    {
        Settings.AllowLan = on;
        Save();
        UpdateSharing(true);
    }

    void UpdateSharing(bool byUser)
    {
        if (!Settings.AllowLan) { StopSharing(); return; }
        if (!IsConnected || _share is not null) return;
        try
        {
            _share = new(CoreProcess.UsablePort(LanShare.UsualPort), _guestPorts.Http, _guestPorts.Socks);
            SharePort = _share.Port;
            if (byUser) Shared?.Invoke();
        }
        catch (System.Net.Sockets.SocketException e)
        {
            Settings.AllowLan = false;
            Save();
            SharePort = 0;
            OnPropertyChanged(nameof(SharePort)); // the switch goes back
            Notify(Strings.Get("shareFailed"), e.Message, true);
        }
    }

    void StopSharing() { _share?.Dispose(); _share = null; SharePort = 0; }

    public async Task ConnectAsync(bool allowAutoSelect = true, bool fastest = false)
    {
        if (Selected is null) { Notify(Strings.Get("noServer"), Strings.Get("noServerHint"), true); return; }
        await _switching.WaitAsync();
        try
        {
            if (State != ConnectionState.Disconnected) return;
            State = ConnectionState.Connecting;
            if (fastest || allowAutoSelect && Settings.AutoSelectFastest)
            {
                StatusText = Strings.Get("findingFastest");
                var candidates = Servers.Where(s => s.Group == Selected.Group && s.IsSupported).ToList();
                await PingAsync(candidates);
                if (_testing is { IsCancellationRequested: true }) { await StopAsync(); return; } // the user pressed the button again
                MarkSelected(candidates.Where(s => s.Latency is not null).MinBy(s => s.Latency) ?? throw new CoreException(Strings.Get("allFailed")));
            }
            StatusText = Strings.Get("connecting");
#if IOS
            throw new CoreException(Platform.NoVpnYet);
#pragma warning disable CS0162
#endif
            if (!Selected.IsSupported) throw new CoreException(Selected.Warning!);
            await FindPortsAsync();
            _connectedWith = ConnectionSettings();

            var carrier = CarrierFor(Selected.Server);
            if (Platform.TunnelOnly || Settings.FullTunnel) _bypass = await FindBypassAsync(carrier ?? Selected.Server);
            // Not on the window's thread, which is busy with the animation.
            var (server, bypass) = (Selected.Server, _bypass);
            var (core, apiPort, engine) = await Task.Run(async () =>
            {
                if (carrier is not null) _carrier = await StartCarrierAsync(carrier, bypass);
                else server = await Tunnel.LocateAsync(server);
                var free = CoreProcess.FreePorts(3);
                var api = free[0];
                _guestPorts = (free[1], free[2]);
                var config = ConfigBuilder.Build(server, Settings, api, bypass, _guestPorts, _carrier?.Socks);
                return (await CoreProcess.StartAsync(_coreDirectory, config, Settings.HttpPort, _pendingLogs.Enqueue, ChildProcessJob.Add), api, config.Engine);
            });
            if (_carrier is { } first)
                first.Core.Crashed += message => Ui.Post(async () =>
                {
                    if (_carrier != first) return;
                    await DisconnectAsync();
                    Notify(Strings.Get("crashed"), message, true);
                });
            _core = core;
            core.Crashed += message => Ui.Post(async () =>
            {
                if (_core != core) return;
                await DisconnectAsync();
                Notify(Strings.Get("crashed"), message, true);
            });
            _stats = new(apiPort, engine);
            _activeHttpPort = Settings.HttpPort;
            if (_bypass is not null)
            {
                var tunnel = _tunnel = await Task.Run(() => SystemTunnel.StartAsync(_coreDirectory, Settings, _pendingLogs.Enqueue));
                tunnel.Crashed += message => Ui.Post(async () =>
                {
                    if (_tunnel != tunnel) return;
                    await DisconnectAsync();
                    Notify(Strings.Get("crashed"), message, true);
                });
            }
            else if (Settings.SetSystemProxy) await Task.Run(() => _proxy.Enable(Settings.HttpPort)); // slow on macOS
            _connectedAt = DateTime.UtcNow;
            _nextCount = DateTime.MaxValue; // until the server has answered
            (_quiet, _patience, _heard) = (0, Patience, 0);
            DurationText = "00:00:00";
            State = ConnectionState.Connected;
            _tick.Start();
            UpdateSharing(false);
            _ = CheckConnectionAsync(core, Selected);
#if MACOS
            if (_bypass is null && Settings.SetSystemProxy && !await Task.Run(() => SystemProxy.IsEffective(_activeHttpPort))) Notify(Strings.Get("otherVpn"), Strings.Get("otherVpnHint"), true);
#endif
        }
        catch (Exception e) when (e is CoreException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            await StopAsync();
            Notify(Strings.Get("connectFailed"), e.Message, true);
        }
        finally { _switching.Release(); }
    }

    /// <summary>Moves to other ports if another program or Windows itself holds the chosen ones.</summary>
    async Task FindPortsAsync()
    {
        var (http, socks) = (Settings.HttpPort, Settings.SocksPort);
        // The core of the last connection may still be going away.
        for (var i = 0; i < 3 && await Task.Run(() => CoreProcess.IsPortBusy(http) || CoreProcess.IsPortBusy(socks)); i++) await Task.Delay(300);
        var (newHttp, newSocks) = await Task.Run(() => { var h = CoreProcess.UsablePort(http, socks); return (h, CoreProcess.UsablePort(socks, h)); });
        if ((newHttp, newSocks) == (http, socks)) return;
        (Settings.HttpPort, Settings.SocksPort) = (newHttp, newSocks);
        Save();
        if (!Platform.TunnelOnly) Notify(Strings.Get("portsMoved"), Strings.Get("portsMovedHint", newHttp, newSocks));
    }

    /// <summary>The WARP that other configs are reached through: the own one, or else any.</summary>
    public Server? AnyWarp => OwnWarp ?? Data.Servers.Find(s => s.IsWarp && s.IsSupported);

    /// <summary>The WARP to reach this server through, or null if it is not wanted. If it is wanted and can't be done, this fails, so that nothing goes out directly unnoticed.</summary>
    Server? CarrierFor(Server server)
    {
        if (!Settings.InsideWarp || server.IsWarp) return null;
        var warp = AnyWarp ?? throw new CoreException(Strings.Get("insideNoWarp"));
        return ConfigBuilder.CanGoInside(server) ? warp : throw new CoreException(Strings.Get("insideCant"));
    }

    async Task<Carrier> StartCarrierAsync(Server warp, TunnelBypass? bypass)
    {
        var ports = CoreProcess.FreePorts(2);
        var config = ConfigBuilder.BuildCarrier(await Tunnel.LocateAsync(warp), ports[0], ports[1], bypass);
        return new(await CoreProcess.StartAsync(_coreDirectory, config, ports[1], _pendingLogs.Enqueue, ChildProcessJob.Add), warp.Id, ports[0], ports[1]);
    }

    /// <summary>Finds the way past the full tunnel before it is there.</summary>
    static async Task<TunnelBypass> FindBypassAsync(Server server)
    {
        for (var i = 0; i < 5 && await Task.Run(SystemTunnel.OtherVpn); i++) await Task.Delay(500); // our own may still be going away
        if (await Task.Run(SystemTunnel.OtherVpn)) throw new CoreException(Strings.Get("otherVpn") + " " + Strings.Get("otherVpnHint"));
        var card = await Task.Run(SystemTunnel.Card) ?? throw new CoreException(Strings.Get("noNetwork"));
        if (server.Protocol == ProxyProtocol.Dnstt) return new(card); // its address is no computer; DnsTunnel looks up the DNS servers
        return new(card, await Tunnel.ResolveAsync(server.Address) ?? throw new CoreException(Strings.Get("serverNotFound", server.Address)));
    }

    /// <summary>After changing from Wi-Fi to a cable, for example, the core still uses the old network card.</summary>
    async Task FollowNetworkAsync()
    {
        var change = ++_networkChange;
        await Task.Delay(3000); // changes come in groups
        if (change != _networkChange || _bypass is not { } bypass || !IsConnected) return;
        if (await Task.Run(SystemTunnel.Card) is { } card && card != bypass.Interface && _bypass == bypass) await ReconnectAsync();
    }

    /// <summary>A server can stop answering long after connecting. In the full tunnel that leaves the whole device without internet, so the app has to say why.</summary>
    internal void WatchServer(bool answered)
    {
        if (_core is not { } core || Selected is not { } item) return;
        if (answered)
        {
            // The site of our own question may be out of reach while others open, so whatever comes from the server ends the trouble. Twice, as the last bytes of a dying one come late.
            _heard = DateTime.UtcNow - _heardAt < TimeSpan.FromSeconds(15) ? _heard + 1 : 1;
            _heardAt = DateTime.UtcNow;
            if (IsTrouble && _heard >= 2) { (_quiet, _patience) = (0, Patience); ShowAnswer(item, true); return; }
        }
        if (_asking) return;
        if (answered && !IsTrouble)
        {
            _quiet = 0;
            if (DateTime.UtcNow - _askedAt > TimeSpan.FromSeconds(5)) _patience = Patience; // not just the answer to our own question
            return;
        }
        if (++_quiet < (IsTrouble ? Math.Min(5, Patience) : _patience)) return;
        _quiet = 0;
        _patience = Math.Min(_patience * 2, Math.Max(Patience, 600));
        _ = CheckConnectionAsync(core, item, true);
    }

    /// <summary>The local core starting says nothing about the server, so make one real request.</summary>
    /// <param name="again">It has answered before, so one lost request does not count yet.</param>
    async Task CheckConnectionAsync(CoreProcess core, ServerItem item, bool again = false)
    {
        if (!again) StatusText = Strings.Get("checking");
        _asking = true;
        var asked = DateTime.UtcNow;
        int? ms;
        try
        {
            ms = await Task.Run(() => LatencyTester.MeasureAsync(_activeHttpPort, Settings.TestUrl, LatencyTester.TimeoutFor(item.Server, _carrier is not null)));
            if (ms is null && again && !IsTrouble && _core == core) ms = await Task.Run(() => LatencyTester.MeasureAsync(_activeHttpPort, Settings.TestUrl, LatencyTester.TimeoutFor(item.Server, _carrier is not null)));
        }
        finally { _asking = false; }
        _askedAt = DateTime.UtcNow;
        if (_core != core) return;
        if (ms is null && again && _heard >= 2 && _heardAt > asked) return; // others were answered meanwhile
        if (ms is null) _heard = 0;
        item.Latency = ms;
        ShowAnswer(item, ms is not null);
    }

    void ShowAnswer(ServerItem item, bool answers)
    {
        item.Failed = IsTrouble = !answers;
        StatusText = Strings.Get(answers ? "connected" : "noResponse");
        Shield = ShieldFor(answers && _tunnel is not null, Settings.DirectCountry, item.Server.IsWarp);
        if (!answers) _nextCount = DateTime.MaxValue;
        else if (_nextCount == DateTime.MaxValue) _nextCount = default;
    }

    /// <summary>Without the full tunnel other apps show the real address, and so do sites that are opened directly.</summary>
    public static string ShieldFor(bool everything, string directCountry, bool warp = false) => !everything ? "" : warp ? Strings.Get("ipWarp") // its addresses count as the own country
        : DirectSites.Countries.FirstOrDefault(c => c.Code == directCountry).Names is { } names ? Strings.Get("ipHiddenExcept", names[Strings.Language]) : Strings.Get("ipHidden");

    /// <summary>Once a day while a server answers; after a failure again in an hour.</summary>
    async Task CountUsageAsync()
    {
        if (DateTime.UtcNow < _nextCount || !UsageCount.IsDue(Data)) return;
        _nextCount = DateTime.UtcNow.AddHours(1);
        if (await UsageCount.SendAsync(Data, _activeHttpPort)) { _nextCount = default; Save(); }
    }

    DateTime _nextAsk;

    /// <summary>Once a day while connected; after a failure again in an hour.</summary>
    async Task AskForUpdateAsync()
    {
        if (DateTime.UtcNow < _nextAsk || IsTrouble || !UpdateCheck.IsDue(Data)) return;
        _nextAsk = DateTime.UtcNow.AddHours(1);
        if (!await UpdateCheck.AskAsync(Data, _activeHttpPort)) return;
        _nextAsk = default;
        NewVersion = UpdateCheck.News(Data);
        Save();
    }

    /// <summary>Opens the download of the newer version in the browser. A television may have none, so there the address is shown.</summary>
    public void GetUpdate()
    {
        if (!Platform.Open(UpdateCheck.Download)) Notify(Strings.Get("updateAt"), UpdateCheck.Address.Replace("https://", ""));
    }

    /// <summary>The notice stays away until there is a still newer version.</summary>
    public void CloseUpdate()
    {
        Data.Update.Closed = NewVersion;
        NewVersion = null;
        Save();
    }

    public async Task DisconnectAsync()
    {
        _testing?.Cancel();
        await _switching.WaitAsync();
        try { await StopAsync(); } finally { _switching.Release(); }
    }

    async Task StopAsync()
    {
        // Proxy first: programs must never be left pointing at a port nobody serves.
        await Task.Run(_proxy.Restore);
        _tick.Stop();
        StopSharing();
        var tunnel = _tunnel;
        (_tunnel, _bypass) = (null, null);
        if (tunnel is not null) await tunnel.DisposeAsync();
        var (core, carrier) = (_core, _carrier);
        (_core, _carrier) = (null, null);
        _stats?.Dispose();
        _stats = null;
        if (core is not null) await core.DisposeAsync();
        if (carrier is not null) await carrier.Core.DisposeAsync();
        ResetTraffic();
        IsTrouble = false;
        Shield = "";
        State = ConnectionState.Disconnected;
        StatusText = Strings.Get("tapToConnect");
    }

    /// <summary>For Windows shutdown, where there is no time to wait; the job object ends the core.</summary>
    public void RestoreProxy() => _proxy.Restore();

    void ResetTraffic()
    {
        _lastTraffic = default;
        Speeds.Clear();
        SpeedsChanged?.Invoke();
        DurationText = "00:00:00";
        DownloadSpeed = UploadSpeed = Strings.Bytes(0, "/s");
        DownloadTotal = UploadTotal = Strings.Bytes(0);
    }

    async Task UpdateTrafficAsync()
    {
        DurationText = (DateTime.UtcNow - _connectedAt).ToString(@"hh\:mm\:ss");
        _ = CountUsageAsync();
        _ = AskForUpdateAsync();
        if (_stats is not { } stats) return;
        try
        {
            var now = await stats.GetProxyTrafficAsync();
            if (_stats != stats) return;
            DownloadSpeed = Strings.Bytes(Math.Max(0, now.Down - _lastTraffic.Down), "/s");
            UploadSpeed = Strings.Bytes(Math.Max(0, now.Up - _lastTraffic.Up), "/s");
            DownloadTotal = Strings.Bytes(now.Down);
            UploadTotal = Strings.Bytes(now.Up);
            Speeds.Add((Math.Max(0, now.Down - _lastTraffic.Down), Math.Max(0, now.Up - _lastTraffic.Up)));
            if (Speeds.Count > 60) Speeds.RemoveAt(0);
            SpeedsChanged?.Invoke();
            var answered = now.Down > _lastTraffic.Down;
            _lastTraffic = now;
            WatchServer(answered);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ObjectDisposedException) { }
    }

    void FlushLogs()
    {
        while (_pendingLogs.TryDequeue(out var line)) Logs.Add(line);
        while (Logs.Count > 500) Logs.RemoveAt(0);
    }
}
