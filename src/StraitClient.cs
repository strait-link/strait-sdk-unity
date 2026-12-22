using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Strait
{
    /// <summary>Persistent key/value storage (e.g. PlayerPrefs). Must survive app restarts.</summary>
    public interface IKeyValueStore
    {
        Task<string?> GetItemAsync(string key);
        Task SetItemAsync(string key, string value);
    }

    /// <summary>In-memory store: the default, and handy in tests. Not persistent.</summary>
    public sealed class MemoryKeyValueStore : IKeyValueStore
    {
        private readonly Dictionary<string, string> _data = new Dictionary<string, string>();
        public Task<string?> GetItemAsync(string key)
        {
            lock (_data) return Task.FromResult<string?>(_data.TryGetValue(key, out var v) ? v : null);
        }
        public Task SetItemAsync(string key, string value)
        {
            lock (_data) _data[key] = value;
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// One HTTP request. <paramref name="jsonBody"/> is null for GET. Return the status code and
    /// body text; throw on network failure (the client turns that into reason "network").
    /// </summary>
    public interface IStraitTransport
    {
        Task<(int Status, string Body)> SendAsync(string method, string url, string? jsonBody);
    }

    /// <summary>
    /// A transport that also returns the response's Retry-After header (or null), so the open/event queue waits at
    /// least as long as a busy server asks (contract B14 backoff, C1). <see cref="HttpClientTransport"/> implements it.
    /// A plain <see cref="IStraitTransport"/> still works: the queue then backs off on its own schedule.
    /// </summary>
    public interface IStraitRetryAfterTransport : IStraitTransport
    {
        Task<(int Status, string Body, string? RetryAfter)> SendWithRetryAfterAsync(string method, string url, string? jsonBody);
    }

    /// <summary>Default transport on System.Net.Http.HttpClient. (WebGL: supply a UnityWebRequest transport.)</summary>
    public sealed class HttpClientTransport : IStraitRetryAfterTransport
    {
        private static readonly Lazy<HttpClient> Shared = new Lazy<HttpClient>(() =>
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        private readonly HttpClient _http;

        public HttpClientTransport(HttpClient? http = null) { _http = http ?? Shared.Value; }

        public async Task<(int Status, string Body)> SendAsync(string method, string url, string? jsonBody)
        {
            var (status, body, _) = await SendWithRetryAfterAsync(method, url, jsonBody);
            return (status, body);
        }

        public async Task<(int Status, string Body, string? RetryAfter)> SendWithRetryAfterAsync(string method, string url, string? jsonBody)
        {
            using (var req = new HttpRequestMessage(new HttpMethod(method), url))
            {
                if (jsonBody != null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                using (var res = await _http.SendAsync(req))
                {
                    var body = res.Content == null ? "" : await res.Content.ReadAsStringAsync();
                    var retryAfter = res.Headers.TryGetValues("Retry-After", out var values) ? string.Join(",", values) : null;
                    return ((int)res.StatusCode, body, retryAfter);
                }
            }
        }
    }

    /// <summary>
    /// Clipboard access for the iPhone paste handoff (contract B19). Only used when the workspace turned on
    /// Paste handoff in Dashboard Settings → iPhone installs (the engine says so live in its /v1/match reply,
    /// <c>ios.pasteHandoff</c>) and device matching found nothing, or by <see cref="StraitClient.ClaimHandoff"/>.
    /// On iOS, <see cref="IosStraitClipboard"/> implements it with UIPasteboard.
    /// </summary>
    public interface IStraitClipboard
    {
        /// <summary>
        /// Whether the clipboard probably holds a web URL, WITHOUT reading it, so iOS shows no prompt
        /// (UIPasteboard detectPatterns, probableWebURL; iOS 15+, false on older iOS).
        /// </summary>
        Task<bool> HasProbableWebUrlAsync();
        /// <summary>The clipboard text, or null. On iOS this shows the system "Allow Paste" prompt.</summary>
        Task<string?> ReadTextAsync();
    }

    /// <summary>Device fields for the deferred-match fingerprint (must agree with the browser at the tap).</summary>
    public sealed class DeviceFields
    {
        /// <summary>Use <see cref="StraitCore.PortraitScreenWidth"/>(logical width, logical height) — B2, B17.</summary>
        public int ScreenWidth { get; set; }
        public double PixelRatio { get; set; }
        /// <summary>BCP-47 locale, e.g. "en-IN".</summary>
        public string Language { get; set; } = "en";
        /// <summary>IANA zone, e.g. "Asia/Kolkata".</summary>
        public string Timezone { get; set; } = "XX";
    }

    public sealed class StraitConfig
    {
        /// <summary>Workspace publishable key (st_pub_live_…), Dashboard → Get started. Never a secret key.</summary>
        public string PublishableKey { get; set; } = "";
        /// <summary>Your Strait link host, e.g. https://go.yourbrand.com</summary>
        public string Endpoint { get; set; } = "";
        /// <summary>Extra hosts serving your short links (custom domains): "go.hilltop.example" or "https://go.hilltop.example".</summary>
        public IList<string> LinkHosts { get; set; } = new List<string>();
        /// <summary>Persists "deferred check done" and unsent open reports across launches (e.g. a PlayerPrefs store). Default: in-memory.</summary>
        public IKeyValueStore? Storage { get; set; }
        /// <summary>Android: returns the Play Install Referrer string, or null. Only called when Platform is "android".</summary>
        public Func<Task<string?>>? InstallReferrer { get; set; }
        /// <summary>"ios", "android" or "other".</summary>
        public string Platform { get; set; } = "other";
        /// <summary>
        /// A WebGL player build: a web page has no install, so contract B28's "came back" notes are never sent. Set by the
        /// compiler (UNITY_WEBGL); internal so tests can set it.
        /// </summary>
        internal bool WebBuild { get; set; } =
#if UNITY_WEBGL && !UNITY_EDITOR
            true;
#else
            false;
#endif
        /// <summary>Collects the device fingerprint fields. Called on demand.</summary>
        public Func<DeviceFields?>? DeviceFields { get; set; }
        /// <summary>
        /// Obsolete and ignored. The customer now chooses the iPhone deferred-link method in Dashboard Settings →
        /// iPhone installs (device matching, paste handoff, both or neither), and the SDK reads that choice live
        /// from the engine's /v1/match reply on the once-per-install check, so a change needs no app release
        /// (contract B19). Kept so existing code still compiles.
        /// </summary>
        [Obsolete("Ignored: Paste handoff is switched on or off in Dashboard Settings → iPhone installs and read from the engine at runtime.")]
        public bool ClipboardBoost { get; set; }
        /// <summary>Clipboard access for the paste handoff. Default: <see cref="IosStraitClipboard"/> in iOS player builds, else none.</summary>
        public IStraitClipboard? Clipboard { get; set; }
        /// <summary>HTTP transport. Default: <see cref="HttpClientTransport"/>.</summary>
        public IStraitTransport? Transport { get; set; }
        /// <summary>Clock in Unix ms. Default: system clock. (Tests inject a fake.)</summary>
        public Func<long>? Clock { get; set; }
        /// <summary>Random number in [0, 1) for the queue backoff jitter (C1). Default: System.Random. (Tests inject a fake.)</summary>
        public Func<double>? Random { get; set; }
        /// <summary>
        /// What the game runs on, sent as <c>deviceClass</c> with /v1/resolve and /v1/open (contract B14):
        /// "phone" or "tablet"; anything else, null or a throw sends nothing. iPadOS Safari sends a Mac user agent,
        /// so only the app can tell the engine it is an iPad. Default: none (the README's
        /// <c>StraitDevice.Class</c> uses <see cref="StraitCore.DeviceClassForModel"/> on iOS and
        /// <see cref="StraitCore.DeviceClassForSize"/> of <c>smallestScreenWidthDp</c> on Android).
        /// </summary>
        public Func<string?>? DeviceClass { get; set; }
        /// <summary>
        /// The game's install time in Unix ms, or null when unknown (contract B6a). Android Auto Backup and restored
        /// iPhones bring back the "deferred check done" flag (PlayerPrefs is backed up), so a reinstall from a link
        /// would skip its deferred link and go uncounted; with this, a changed install time runs the check again.
        /// Android: <c>PackageManager.getPackageInfo(packageName, 0).firstInstallTime</c>; iOS: a marker file excluded
        /// from backup (the QuickStart sample's <c>StraitDevice.InstallTime</c>). A throw counts as unknown.
        /// Default: none (the flag alone, as before).
        /// </summary>
        public Func<long?>? InstallTime { get; set; }

        /// <summary>
        /// Consent first (contract B31, shared-spec ADR 0015): true = no answer stored yet reads as off, so nothing
        /// about the device or the player is sent until the game calls <c>SetEnabled(true)</c> after the player agreed
        /// (DPDP / GDPR). The answer is kept in <see cref="Storage"/>. Default false: on until <c>SetEnabled(false)</c>.
        /// </summary>
        public bool WaitForConsent { get; set; }
    }

    /// <summary>One event type for every link case (B9). Wire-identical to the React Native SDK's LinkEvent.</summary>
    public sealed class LinkEvent
    {
        /// <summary>Unique per open; also the id Strait records this open under (B14).</summary>
        public string Id { get; internal set; } = "";
        /// <summary>"direct" = opened by a link; "deferred" = link tapped before install.</summary>
        public string Kind { get; internal set; } = "";
        /// <summary>app_link · custom_scheme · install_referrer · fingerprint · clipboard · push (<see cref="LinkRoutes"/>).</summary>
        public string Route { get; internal set; } = "";
        /// <summary>closed · background · foreground (<see cref="LinkAppStates"/>).</summary>
        public string AppState { get; internal set; } = "";
        public bool Matched { get; internal set; }
        /// <summary>Why it didn't match: not_found, expired, password_protected, no_match, network, invalid_url, …</summary>
        public string? Reason { get; internal set; }
        /// <summary>The URL the OS gave the app (direct links).</summary>
        public string? RawUrl { get; internal set; }
        /// <summary>The destination to navigate to.</summary>
        public string? Url { get; internal set; }
        public string? Path { get; internal set; }
        public IReadOnlyDictionary<string, string>? Params { get; internal set; }
        public string? LinkId { get; internal set; }
        /// <summary>Time spent resolving, ms.</summary>
        public long Ms { get; internal set; }
        /// <summary>When the link arrived, Unix ms.</summary>
        public long At { get; internal set; }
    }

    /// <summary>Fired the moment a link arrives, before resolving; the matching LinkEvent has the same Id.</summary>
    public sealed class LinkStart
    {
        public string Id { get; internal set; } = "";
        public string Kind { get; internal set; } = "";
        public string AppState { get; internal set; } = "";
        public string? RawUrl { get; internal set; }
        public long At { get; internal set; }
    }

    /// <summary>
    /// Strait deep-linking client: a port of sdk-react-native/src/strait.ts with no Unity
    /// dependency. The game feeds it URLs and lifecycle changes (see README); it never throws
    /// from link handling (B10). Continuations resume on the caller's SynchronizationContext,
    /// so when called from Unity's main thread, events are raised on the main thread.
    /// Every open is reported to Strait exactly once (B14); reports that don't get through are
    /// saved in <see cref="StraitConfig.Storage"/> and retried.
    /// </summary>
    public sealed class StraitClient
    {
        /// <summary>This SDK's version (equals package.json; a test checks it).</summary>
        public const string SdkVersion = "0.9.9";
        /// <summary>
        /// <c>sdkVersion</c> on every call that records an app open or install (contract B25, shared-spec ADR 0007):
        /// the SDK names itself, so the engine can tell which SDK and version an app runs. Never on /v1/event or /v1/lookup.
        /// </summary>
        private const string WireSdkVersion = "unity/" + SdkVersion;
        public const string DeferredFlag = "strait.deferredChecked";
        /// <summary>Storage key of the unsent open reports (JSON array).</summary>
        public const string QueueKey = "strait.pendingOpens";
        /// <summary>Storage key of the remembered tap (contract B15): <c>{"clickId":…,"at":…}</c>, or empty.</summary>
        public const string TapKey = "strait.lastTap";
        /// <summary>Storage key of the install time stored with the flag (contract B6a), decimal Unix ms.</summary>
        public const string InstallTimeKey = "strait.installTime";
        /// <summary>Storage key of the opt-out switch (<see cref="SetEnabled"/>): "0" = off; absent or unreadable = on.</summary>
        public const string EnabledKey = "strait.enabled";
        /// <summary>
        /// Storage key of the install's tap (contract B28): <c>{"clickId":…,"at":…,"sent":[…]}</c>, or empty. Written once by
        /// the install's own first open, never by later taps; feeds the day 1 / 7 / 30 "came back" notes.
        /// </summary>
        public const string InstallTapKey = "strait.installTap";
        /// <summary>Storage key of the last push token sent for uninstall tracking (contract B33): <c>{"token":…,"at":…}</c>.</summary>
        public const string PushTokenKey = "strait.pushToken";

        private readonly StraitConfig _config;
        private readonly string _base;
        private readonly IReadOnlyList<string> _linkHosts;
        private readonly IKeyValueStore _storage;
        private readonly IStraitTransport _transport;
        private readonly Func<long> _now;
        private readonly Func<double> _random;
        private readonly AppStateTracker _tracker = new AppStateTracker();
        private readonly object _gate = new object();
        private readonly List<LinkEvent> _events = new List<LinkEvent>();
        private readonly List<Action<LinkEvent>> _listeners = new List<Action<LinkEvent>>();
        private readonly List<Action<LinkStart>> _startListeners = new List<Action<LinkStart>>();
        // Queue operations run one at a time (storage is async).
        private readonly SemaphoreSlim _queueLock = new SemaphoreSlim(1, 1);
        private Task? _flushing;
        // C1: after a 429/5xx the queue waits RetryDelayMs (exponential, jittered, at least the Retry-After) before it
        // sends again; any other answer ends the wait; no answer adds none. In memory (guarded by _gate).
        private int _failures;
        private long _holdUntil;
        /// <summary>B28: the running "came back" check (guarded by _gate): one at a time.</summary>
        private Task? _returnCheck;
        // Remembered-tap writes are chained so a TrackEvent right after an open sees them.
        private Task _tapWrite = Task.CompletedTask;
        private readonly object _tapGate = new object();
        private bool _started;
        /// <summary>A direct link arrived in this launch (B6: the first-launch check then stays quiet).</summary>
        private volatile bool _directArrived;
        private volatile bool _stopped;
        /// <summary>Opt-out switch, read from storage once (unreadable = on); a SetEnabled during the read wins.</summary>
        private bool? _enabled;
        /// <summary>1 = the first-launch check was skipped because the SDK was off: SetEnabled(true) runs it (once: Interlocked).</summary>
        private int _deferredDue;
        /// <summary>B27: <see cref="SetUserId"/>'s value, in memory only (guarded by _gate), already hashed when it was an email or phone.</summary>
        private UserIdFieldResult? _userId;
        /// <summary>B29: the last link open reported (direct, or the install's matched deferred open). In memory only (guarded by _gate); a screen note clears it.</summary>
        private LinkOpenMark? _lastLinkOpen;
        /// <summary>B29 (ADR 0013): opens whose send waits for the engine's answer, by openId (guarded by _gate).</summary>
        private readonly Dictionary<string, Task> _openSends = new Dictionary<string, Task>();

        public StraitClient(StraitConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            if (string.IsNullOrWhiteSpace(config.PublishableKey))
                throw new ArgumentException("StraitClient: publishableKey is required", nameof(config));
            if (string.IsNullOrWhiteSpace(config.Endpoint))
                throw new ArgumentException("StraitClient: endpoint is required", nameof(config));
            _base = (config.Endpoint ?? "").TrimEnd('/');
            _linkHosts = StraitCore.NormalizeLinkHosts(_base, config.LinkHosts);
            _storage = config.Storage ?? new MemoryKeyValueStore();
            _transport = config.Transport ?? new HttpClientTransport();
            _now = config.Clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _random = config.Random ?? StraitCore.DefaultRandom;
        }

        /// <summary>Hosts treated as Strait short-link hosts (endpoint host + LinkHosts), lower-cased.</summary>
        public IReadOnlyList<string> LinkHosts => _linkHosts;

        // ------------------------------------------------------------------ events

        /// <summary>Every link event. A new subscriber first receives all past events (replay).</summary>
        public event Action<LinkEvent> OnLink
        {
            add
            {
                if (value == null) return;
                LinkEvent[] past;
                lock (_gate) { past = _events.ToArray(); _listeners.Add(value); }
                foreach (var e in past) SafeInvoke(value, e);
            }
            remove { if (value != null) lock (_gate) _listeners.Remove(value); }
        }

        /// <summary>A link just arrived and is being resolved (show a loading state until OnLink with the same Id).</summary>
        public event Action<LinkStart> OnLinkStart
        {
            add { if (value != null) lock (_gate) _startListeners.Add(value); }
            remove { if (value != null) lock (_gate) _startListeners.Remove(value); }
        }

        /// <summary>Snapshot of every event so far.</summary>
        public IReadOnlyList<LinkEvent> Events { get { lock (_gate) return _events.ToArray(); } }

        // ------------------------------------------------------------------ lifecycle

        /// <summary>
        /// Handle the launch URL (Unity: Application.absoluteURL; null/empty if none) as "closed",
        /// or else run the deferred check once per install (B6): skipped, but still marked done,
        /// when the first launch was itself opened by a link; marked done only once the engine
        /// answered. Then sends any saved open reports. Call once; later calls are no-ops.
        /// </summary>
        public async Task Start(string? initialUrl)
        {
            lock (_gate)
            {
                if (_started) return;
                _started = true;
                _stopped = false;
            }
            DropStaleTap(Now()); // B18: an expired remembered tap is deleted, not kept until the next event
            bool hasInitial = !string.IsNullOrEmpty(initialUrl);
            string? flag;
            try { flag = await _storage.GetItemAsync(DeferredFlag); }
            catch { flag = "1"; } // unreadable storage = already checked: don't risk a stale deferred jump every launch
            // B6a: the install time stored with the flag tells a restored backup of another install from this one.
            string? storedInstallTime;
            try { storedInstallTime = await _storage.GetItemAsync(InstallTimeKey); }
            catch { storedInstallTime = null; }
            long? installTime;
            try { installTime = _config.InstallTime?.Invoke(); }
            catch { installTime = null; }
            var state = StraitCore.FirstLaunchState(flag, storedInstallTime, installTime);
            if (state.ClearFlag) await Write(DeferredFlag, ""); // first, so dying in between is still a first launch
            if (state.StoreInstallTime != null) await Write(InstallTimeKey, state.StoreInstallTime);
            bool firstLaunch = state.FirstLaunch;
            // B28: a new install (or a restored backup of another one) starts without an install tap.
            if (firstLaunch) await Write(InstallTapKey, "");
            if (hasInitial)
            {
                // Opened by a link on first launch = the user's intent right now: no deferred
                // check, but this open still counts as the install's first.
                if (firstLaunch) await SetFlag();
                await HandleUrlInternal(initialUrl!, LinkAppStates.Closed, firstLaunch);
            }
            else if (firstLaunch)
            {
                if (await IsEnabled()) await FirstCheck();
                else
                {
                    // Opted out: not marked done, runs when switched back on (or now, if that just happened).
                    Interlocked.Exchange(ref _deferredDue, 1);
                    if (await IsEnabled() && Interlocked.Exchange(ref _deferredDue, 0) == 1) await FirstCheck();
                }
            }
            _ = CheckReturn();
            _ = Flush();
        }

        /// <summary>
        /// The once-per-install check; marked done only once the engine answered (offline → next launch;
        /// switched off meanwhile → when back on).
        /// </summary>
        private async Task FirstCheck()
        {
            var e = await RunDeferred(true);
            if (e.Reason == "disabled") Interlocked.Exchange(ref _deferredDue, 1);
            else if (e.Reason != "network") await SetFlag();
        }

        private Task SetFlag() => Write(DeferredFlag, "1");

        private async Task Write(string key, string value)
        {
            try { await _storage.SetItemAsync(key, value); }
            catch { /* best effort */ }
        }

        /// <summary>
        /// A URL delivered while the app is running (Unity: Application.deepLinkActivated). Labelled
        /// background/foreground by the lifecycle tracker. Returns null after <see cref="Stop"/>.
        /// </summary>
        public async Task<LinkEvent?> HandleUrl(string raw)
        {
            if (_stopped) return null;
            return await HandleUrlInternal(raw, _tracker.Classify(Now()));
        }

        /// <summary>
        /// The player tapped a push notification that carries a link (contract B32): call this from your push
        /// plugin's "notification opened" callback with that link (a Strait short link, or any link your game routes),
        /// instead of opening it. It routes like any link (<c>OnLink</c>) and Strait records the open with route
        /// <c>push</c>, joined to the link's tap. <paramref name="launched"/>: the tap launched the game (it was closed).
        /// Returns null after <see cref="Stop"/>.
        /// </summary>
        public async Task<LinkEvent?> HandlePushOpen(string url, bool launched = false)
        {
            if (_stopped) return null;
            return await HandleUrlInternal(url, launched ? LinkAppStates.Closed : _tracker.Classify(Now()), push: true);
        }

        /// <summary>
        /// Feed lifecycle changes: "active", "background" or "inactive" (<see cref="AppLifecycle"/>).
        /// Becoming active also sends any saved open reports (and a due "came back" note, B28).
        /// </summary>
        public void OnAppState(string state, long nowMs)
        {
            if (_stopped || state == null) return;
            _tracker.OnState(state, nowMs);
            if (state == AppLifecycle.Active)
            {
                _ = Flush();
                _ = CheckReturn();
            }
        }

        /// <summary>Same as <see cref="OnAppState(string, long)"/> using the configured clock.</summary>
        public void OnAppState(string state) => OnAppState(state, Now());

        /// <summary>Stop handling URLs and lifecycle changes. Subscribers and past events are kept.</summary>
        public void Stop()
        {
            lock (_gate) { _stopped = true; _started = false; }
        }

        /// <summary>
        /// Re-run the deferred check now (debugging); doesn't touch the once-per-install flag and
        /// sends no openId, so it never adds an install.
        /// </summary>
        public Task<LinkEvent> CheckDeferred() => RunDeferred(false);

        /// <summary>
        /// Checks this game's Strait setup (contract B23): one GET of the link host's assetlinks.json (Android) or
        /// apple-app-site-association (iOS), then <see cref="global::Strait.Doctor.Findings"/>. Call it from a debug
        /// build; it never runs by itself and never throws. <paramref name="appId"/> = Application.identifier;
        /// <paramref name="certSha256"/> = the Android signing certificate, if the game can read it. Each finding is
        /// passed to <paramref name="log"/> (Unity: Debug.Log; default Console.WriteLine) with a "[Strait doctor]" prefix.
        /// Platform "other" (the Editor) checks the key and endpoint only.
        /// </summary>
        public async Task<DoctorReport> Doctor(string? appId = null, string? certSha256 = null, Action<string>? log = null)
        {
            var platform = _config.Platform;
            DoctorFile? file = null;
            if ((platform == "android" || platform == "ios") && global::Strait.Doctor.Host(_config.Endpoint) != null)
            {
                try
                {
                    var (status, body) = await _transport.SendAsync("GET", _base + global::Strait.Doctor.FilePath(platform), null);
                    file = new DoctorFile(status, body);
                }
                catch { file = new DoctorFile(null, null); }
            }
            var report = global::Strait.Doctor.Findings(_config.PublishableKey, _config.Endpoint, platform, appId, certSha256, file);
            foreach (var f in report.Findings)
            {
                try { (log ?? Console.WriteLine)("[Strait doctor] " + f); }
                catch { /* a throwing logger must not break the check */ }
            }
            return report;
        }

        /// <summary>
        /// Paste-button alternative of the clipboard boost (contract B19): give it the text your own paste control
        /// received (e.g. a UIPasteControl, no prompt: the person's tap is the consent). A Strait handoff link is
        /// claimed with POST /v1/handoff/claim for an exact match and raised as a deferred event (route "clipboard");
        /// any other text gives matched:false, reason "not_handoff", without a network call. Never throws.
        /// </summary>
        public async Task<LinkEvent> ClaimHandoff(string? text)
        {
            long t0 = Now();
            var id = StraitCore.NewOpenId(t0);
            Announce(new LinkStart { Id = id, Kind = "deferred", AppState = LinkAppStates.Closed, At = t0 });
            var ev = new LinkEvent { Id = id, Kind = "deferred", Route = LinkRoutes.Clipboard, AppState = LinkAppStates.Closed, At = t0 };
            try
            {
                var token = StraitCore.ParseHandoffUrl(text, _linkHosts);
                if (token == null)
                {
                    ev.Matched = false;
                    ev.Reason = "not_handoff";
                }
                else if (!await IsEnabled())
                {
                    ev.Matched = false;
                    ev.Reason = "disabled";
                }
                else
                {
                    var res = await Claim(token, id, t0);
                    if (IsTrue(res.Json, "matched")) ApplyClaim(ev, res, t0);
                    else { ev.Matched = false; ev.Reason = Str(res.Json, "reason") ?? "handoff_unknown"; }
                }
            }
            catch
            {
                ev.Matched = false;
                ev.Reason = "network";
                ev.Url = null; ev.Path = null; ev.Params = null; ev.LinkId = null;
            }
            ev.Ms = Now() - t0;
            return Emit(ev);
        }

        /// <summary>Open reports and events (B13a) saved while offline, waiting to be sent (debugging).</summary>
        public Task<int> PendingOpenReports() => Serial(async () => (await ReadQueue()).Count);

        /// <summary>Send saved open reports and events now (also happens on Start and when the app becomes active).</summary>
        public Task FlushOpenReports() => Flush();

        /// <summary>
        /// Opt-out switch for consent flows (default on, kept in <see cref="StraitConfig.Storage"/> across launches as
        /// <c>strait.enabled</c>). Off: no open reports, no events, no deferred or clipboard matching, nothing
        /// remembered; reports saved earlier and the remembered tap are deleted. A link that carries its own destination
        /// still reaches OnLink; a short link is looked up through /v1/lookup, which records nothing (no tap, no open,
        /// no tap id), so it still routes (reason "disabled" only if that lookup fails). Back on: sending resumes, and a
        /// first-launch check skipped while off runs now. Never throws.
        /// </summary>
        public async Task SetEnabled(bool enabled)
        {
            // B33: read before the switch flips, so the engine can be asked to forget this phone's push token.
            string? pushed = null;
            if (!enabled && await IsEnabled())
            {
                try { pushed = await _storage.GetItemAsync(PushTokenKey); } catch { pushed = null; }
            }
            lock (_gate)
            {
                _enabled = enabled;
                if (!enabled) { _userId = null; _lastLinkOpen = null; }
            }
            try { await _storage.SetItemAsync(EnabledKey, enabled ? "1" : "0"); }
            catch { /* best effort: this launch still honours it */ }
            if (!enabled)
            {
                if (!string.IsNullOrEmpty(pushed)) await ForgetPushToken(pushed!);
                // Opting out also deletes what was saved to send later.
                await Serial(async () => { await WriteQueue(new List<Dictionary<string, object?>>()); return true; });
                Task tap;
                lock (_tapGate) { tap = _tapWrite = ClearTap(_tapWrite); }
                await tap;
                return;
            }
            if (Interlocked.Exchange(ref _deferredDue, 0) == 1) await FirstCheck();
            _ = Flush();

            async Task ClearTap(Task prev)
            {
                try { await prev; } catch { }
                try { await _storage.SetItemAsync(TapKey, ""); } catch { /* best effort */ }
                // B28: an install that opted out never sends a "came back" note again.
                try { await _storage.SetItemAsync(InstallTapKey, ""); } catch { /* best effort */ }
            }
        }

        /// <summary>
        /// Your own user id, after your sign-in (contract B27): later <see cref="TrackEvent"/> calls carry it to your
        /// app.event webhook (<c>userId</c>, <c>userIdHashed</c>), so you can join Strait events to your users. An email or
        /// phone number is hashed here (SHA-256) and never leaves the device. Kept in memory only: call it again when the
        /// game starts with a user already signed in, and <c>SetUserId(null)</c> on sign-out. Empty, longer than 128
        /// characters or holding control characters = cleared. Ignored while switched off (<see cref="SetEnabled"/>(false)
        /// also clears it). Never logged. Never throws.
        /// </summary>
        public void SetUserId(string? id)
        {
            UserIdFieldResult? field;
            try { field = StraitCore.UserIdField(id); }
            catch { field = null; } // never throws; nothing sent rather than a raw value
            bool unknown;
            lock (_gate)
            {
                if (_enabled == false) field = null;
                _userId = field;
                unknown = field != null && !_enabled.HasValue;
            }
            // The switch not read yet (SetUserId before Start): drop the id if the stored switch says off.
            if (unknown) _ = DropUserIdIfOff(field!);
        }

        private async Task DropUserIdIfOff(UserIdFieldResult field)
        {
            try
            {
                if (await IsEnabled()) return;
                lock (_gate) if (ReferenceEquals(_userId, field)) _userId = null;
            }
            catch { /* IsEnabled never throws */ }
        }

        /// <summary>
        /// Uninstall tracking (contract B33, off until your workspace turns it on): pass the game's push token every launch
        /// and whenever it changes. Android: the FCM registration token (Firebase Unity SDK <c>FirebaseMessaging.GetTokenAsync()</c>
        /// / <c>TokenReceived</c>); iPhone: the APNs device token in hex (Unity's <c>NotificationServices.deviceToken</c> or
        /// Mobile Notifications' <c>iOSNotificationCenter</c> device token). Sent at most once a day or when it changes,
        /// with the install's tap, never while switched off. Strait then sends one silent push a day: check it with
        /// <see cref="StraitCore.IsUninstallCheck"/> and show nothing for it. Never throws.
        /// </summary>
        public async Task SetPushToken(string token)
        {
            try
            {
                token = (token ?? "").Trim();
                var platform = _config.Platform;
                if (token.Length == 0 || (platform != "ios" && platform != "android") || !await IsEnabled()) return;
                long now = Now();
                string? stored = null, tap = null;
                try { stored = await _storage.GetItemAsync(PushTokenKey); tap = await _storage.GetItemAsync(InstallTapKey); } catch { /* as unset */ }
                var due = StraitCore.PushTokenDue(stored, token, now);
                if (!due.Send) return;
                var body = new List<KeyValuePair<string, object?>> { Kv("publishableKey", _config.PublishableKey), Kv("platform", platform), Kv("token", token) };
                if (due.PreviousToken != null) body.Add(Kv("previousToken", due.PreviousToken));
                var clickId = StraitCore.InstallTapClickId(tap);
                if (clickId != null) body.Add(Kv("clickId", clickId));
                body.Add(Kv("sdkVersion", WireSdkVersion));
                var r = await Call("POST", "/v1/push-token", body);
                // Kept only after the engine took it (and only while still on); a failure retries at the next call.
                if (r.Ok && !SwitchedOff()) await _storage.SetItemAsync(PushTokenKey, StraitCore.PushTokenValue(token, now));
            }
            catch { /* never throws; the next call retries */ }
        }

        /// <summary>B33: switching off asks the engine to delete the push token (once, best effort) and forgets it here.</summary>
        private async Task ForgetPushToken(string stored)
        {
            try
            {
                var platform = _config.Platform;
                if (StraitJson.Parse(stored) is Dictionary<string, object?> v && v.TryGetValue("token", out var t) && t is string token && token.Length > 0
                    && (platform == "ios" || platform == "android"))
                {
                    // lookupOnly: the one call that may leave while switching off (it deletes, records nothing).
                    await Call("POST", "/v1/push-token", new List<KeyValuePair<string, object?>>
                    {
                        Kv("publishableKey", _config.PublishableKey), Kv("platform", platform), Kv("token", token), Kv("forget", true),
                    }, lookupOnly: true);
                }
            }
            catch { /* best effort */ }
            try { await _storage.SetItemAsync(PushTokenKey, ""); } catch { /* best effort */ }
        }

        /// <summary>
        /// Contract B29: call it on the screen your router opened for a link, within 30 s of the open, e.g.
        /// <c>Strait.ScreenShown("ProductScreen")</c>. One note per link open (the first call wins); a name is 1-64 of
        /// letters, digits and <c>_ . : / -</c>, anything else sends nothing. Nothing while switched off or waiting for
        /// consent. Offline or busy, it is saved and retried like an open report. Never throws.
        /// </summary>
        public void ScreenShown(string name)
        {
            try
            {
                long now = Now();
                ScreenNoteResult? note;
                lock (_gate)
                {
                    if (_enabled != true) return; // off, waiting for consent, or not started (no link open yet)
                    note = StraitCore.ScreenNote(name, _lastLinkOpen, now);
                    if (note != null) _lastLinkOpen = null; // one note per open
                }
                if (note == null) return;
                _ = ReportScreen(new Dictionary<string, object?>
                {
                    ["type"] = "screen", ["openId"] = note.OpenId, ["kind"] = "screen", ["screen"] = note.Screen,
                    ["platform"] = _config.Platform, ["at"] = now, ["sdkVersion"] = WireSdkVersion,
                }, note.OpenId);
            }
            catch { /* never throws */ }
        }

        /// <summary>
        /// Never ahead of its open: while the open's send is in flight the note waits for its answer, and while the
        /// open waits in the queue (offline) the note waits behind it. Never throws.
        /// </summary>
        private async Task ReportScreen(Dictionary<string, object?> note, string openId)
        {
            try
            {
                while (true)
                {
                    Task? sending;
                    lock (_gate) _openSends.TryGetValue(openId, out sending);
                    if (sending == null) break;
                    await sending;
                }
                var behind = await Serial(async () =>
                {
                    var q = await ReadQueue();
                    if (!HoldsOpen(q, openId)) return false;
                    if (await IsEnabled()) { q.Add(note); await WriteQueue(Prune(q)); }
                    return true;
                });
                if (!behind && await IsEnabled()) await Report(note);
            }
            catch { /* never throw */ }
        }

        /// <summary>B29: marks an open's send as in flight; call the result once it is answered (and queued if it failed).</summary>
        private Action OpenSending(string id)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate) _openSends[id] = done.Task;
            return () =>
            {
                lock (_gate) if (_openSends.TryGetValue(id, out var t) && t == done.Task) _openSends.Remove(id);
                done.TrySetResult(true);
            };
        }

        /// <summary>Known to be off right now (no storage read; for synchronous checks such as the clipboard skip).</summary>
        private bool SwitchedOff()
        {
            lock (_gate) return _enabled == false;
        }

        /// <summary>
        /// The opt-out switch's current value (see <see cref="SetEnabled"/>). Nothing stored (or unreadable storage) =
        /// the default: on, or off until consent with <see cref="StraitConfig.WaitForConsent"/> (B31).
        /// </summary>
        public async Task<bool> IsEnabled()
        {
            bool? known;
            lock (_gate) known = _enabled;
            if (known.HasValue) return known.Value;
            string? v;
            try { v = await _storage.GetItemAsync(EnabledKey); }
            catch { v = null; }
            lock (_gate) return _enabled ??= v == null ? !_config.WaitForConsent : v != "0";
        }

        // ------------------------------------------------------------------ fingerprint + events

        /// <summary>Send this app's fingerprint (origin "app") to the engine. Parsed response, or null on network failure.</summary>
        public async Task<Dictionary<string, object?>?> ReportFingerprint()
        {
            try
            {
                var fields = new List<KeyValuePair<string, object?>>
                {
                    Kv("publishableKey", _config.PublishableKey),
                    Kv("origin", "app"),
                };
                AddDevice(fields);
                return (await Call("POST", "/v1/debug/fingerprint", fields)).Json;
            }
            catch { return null; }
        }

        /// <summary>The engine's comparison of the app and browser fingerprints on this network; null on network failure.</summary>
        public async Task<Dictionary<string, object?>?> CompareFingerprint()
        {
            try
            {
                return (await Call("GET", "/v1/debug/fingerprint?publishableKey=" + Uri.EscapeDataString(_config.PublishableKey ?? ""), null)).Json;
            }
            catch { return null; }
        }

        /// <summary>
        /// Conversion / revenue event. True when the engine accepted it (2xx). Carries the tap id of the
        /// last attributed link open (at most 7 days old, contract B15) unless <paramref name="clickId"/> is given.
        /// Pass your order id as <paramref name="eventId"/> (1-64 of A-Z a-z 0-9 _ . : -): the engine stores each
        /// eventId once (else the SDK makes one). False = not accepted now; when the network or the server was the
        /// reason (no answer, 429, 5xx), the event is kept and sent later with the open reports (contract B13a).
        /// </summary>
        public async Task<bool> TrackEvent(string name, double? value = null, string? currency = null, string? linkId = null, string? clickId = null,
            string? eventId = null)
        {
            // B27: the user at the moment of the call (before any await), so a sign-out right after can't change it.
            UserIdFieldResult? user;
            lock (_gate) user = _userId;
            try
            {
                if (!await IsEnabled()) return false;
                Task pending;
                lock (_tapGate) pending = _tapWrite;
                await pending;
                string? stored = null;
                try { stored = await _storage.GetItemAsync(TapKey); }
                catch { stored = null; }
                if (StraitCore.StaleTap(stored, Now())) DropStaleTap(Now()); // B18: delete, don't just ignore
                long at = Now();
                if (SwitchedOff()) user = null; // switched off meanwhile: the id goes nowhere
                // B13a: built once (tap id chosen now), with an eventId so a retry is stored once. Null values are left
                // out of the JSON; the publishable key is added at send time, never saved.
                var ev = new Dictionary<string, object?>
                {
                    ["type"] = "event", ["at"] = at, ["event"] = name, ["platform"] = _config.Platform,
                    ["eventId"] = string.IsNullOrEmpty(eventId) ? StraitCore.NewEventId(at) : eventId,
                    ["value"] = value, ["currency"] = currency, ["linkId"] = linkId,
                    ["clickId"] = StraitCore.EventClickId(stored, at, clickId),
                    // B27: the id at track time, so a queued event keeps it; never on any other call.
                    ["userId"] = user?.UserId, ["userIdHashed"] = user?.UserIdHashed,
                };
                var status = await Report(ev);
                return status >= 200 && status < 300;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ internals

        /// <summary>
        /// Remember the tap id of an attributed open (B15), or forget it (null) when a newer attributed
        /// open has no tap id the SDK knows. Never throws; failures are ignored.
        /// </summary>
        /// <param name="install">This open is the install's own first open: its tap id is kept once as the install tap (B28), never overwritten.</param>
        private void NoteTap(string? clickId, long at, bool install = false)
        {
            var value = clickId != null ? StraitCore.RememberTap(clickId, at) : "";
            lock (_tapGate)
            {
                var prev = _tapWrite;
                _tapWrite = Write(prev);
            }

            async Task Write(Task prev)
            {
                try { await prev; } catch { }
                // Checked inside the chain: a reply that lands after SetEnabled(false) keeps no tap.
                try
                {
                    if (!await IsEnabled()) return;
                    await _storage.SetItemAsync(TapKey, value);
                    if (install && clickId != null && string.IsNullOrEmpty(await _storage.GetItemAsync(InstallTapKey)))
                        await _storage.SetItemAsync(InstallTapKey, StraitCore.InstallTapValue(clickId, at));
                }
                catch { /* best effort */ }
            }
        }

        /// <summary>
        /// B18: delete an expired remembered tap instead of only ignoring it. The value is re-read inside the
        /// chained write so a newer tap written meanwhile is never lost. Never throws.
        /// </summary>
        private void DropStaleTap(long now)
        {
            lock (_tapGate)
            {
                var prev = _tapWrite;
                _tapWrite = Drop(prev);
            }

            async Task Drop(Task prev)
            {
                try { await prev; } catch { }
                try
                {
                    if (StraitCore.StaleTap(await _storage.GetItemAsync(TapKey), now))
                        await _storage.SetItemAsync(TapKey, "");
                }
                catch { /* best effort */ }
            }
        }

        private long Now()
        {
            try { return _now(); } catch { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        }

        private async Task<LinkEvent> HandleUrlInternal(string raw, string appState, bool firstLaunch = false, bool push = false)
        {
            _directArrived = true;
            // B32: an open from a push notification keeps the route "push" wherever the OS route would go.
            var linkRoute = push ? LinkRoutes.Push : LinkRoutes.AppLink;
            long t0 = Now();
            var id = StraitCore.NewOpenId(t0);
            var platform = _config.Platform;
            bool on = await IsEnabled();
            Announce(new LinkStart { Id = id, Kind = "direct", AppState = appState, RawUrl = raw, At = t0 });
            var ev = new LinkEvent { Id = id, Kind = "direct", Route = linkRoute, AppState = appState, RawUrl = raw, At = t0 };
            try
            {
                var c = StraitCore.ClassifyUrl(raw, _linkHosts);
                if (c == null)
                {
                    ev.Matched = false;
                    ev.Reason = "invalid_url";
                }
                else if (c.NeedsResolve && !on)
                {
                    await LookupOnly(ev, raw);
                }
                else if (c.NeedsResolve)
                {
                    // The lookup is also the open report (openId); the engine says whether it
                    // recorded it, and anything short of that is retried via /v1/open.
                    // B18: only host + path (+ utm_source) leave the device or reach storage.
                    var reportedUrl = StraitCore.ReportUrl(raw);
                    var report = NewReport(id, "direct", linkRoute, appState, platform, reportedUrl, null, false, firstLaunch, t0);
                    lock (_gate) _lastLinkOpen = new LinkOpenMark(id, t0);
                    var answered = OpenSending(id);
                    try
                    {
                        var res = await Call("POST", "/v1/resolve", new List<KeyValuePair<string, object?>>
                        {
                            Kv("publishableKey", _config.PublishableKey),
                            Kv("url", reportedUrl),
                            Kv("platform", platform),
                            Kv("openId", id),
                            Kv("appState", appState),
                            Kv("firstLaunch", firstLaunch),
                            Kv("at", t0),
                            Kv("route", push ? LinkRoutes.Push : null), // null = omitted (app_link)
                            Kv("deviceClass", DeviceClassValue()),
                            Kv("sdkVersion", WireSdkVersion),
                        });
                        bool matched = IsTrue(res.Json, "matched");
                        ev.Matched = matched;
                        ev.Reason = matched ? null : (Str(res.Json, "reason") ?? Str(res.Json, "error"));
                        if (matched) SetDestination(ev, Str(res.Json, "longUrl"));
                        if (matched) NoteTap(StraitCore.ReplyClickId(Get(res.Json, "clickId")), t0, firstLaunch);
                        ev.LinkId = Str(res.Json, "linkId");
                        if (!IsTrue(res.Json, "recorded"))
                        {
                            report["matched"] = matched;
                            report["reason"] = ev.Reason;
                            report["linkId"] = ev.LinkId;
                            _ = Report(report);
                        }
                    }
                    catch
                    {
                        ev.Matched = false;
                        ev.Reason = "network";
                        // Switched off while the resolve was out (F4): route the way an opted-out tap does.
                        if (!await IsEnabled()) await LookupOnly(ev, raw);
                        else
                        {
                            report["reason"] = "network";
                            _ = Enqueue(report);
                        }
                    }
                    finally { answered(); }
                }
                else
                {
                    if (on && c.ClickId != null) NoteTap(c.ClickId, t0, firstLaunch);
                    // Navigation never waits for the report.
                    var route = push ? LinkRoutes.Push : c.Route;
                    if (on) lock (_gate) _lastLinkOpen = new LinkOpenMark(id, t0);
                    if (on) _ = Report(NewReport(id, "direct", route, appState, platform, StraitCore.ReportUrl(c.Url), c.ClickId, true, firstLaunch, t0));
                    ev.Route = route;
                    ev.Matched = true;
                    ev.Url = c.Url;
                    ev.Path = c.Path;
                    ev.Params = c.Params;
                }
            }
            catch
            {
                ev.Matched = false;
                ev.Reason ??= "invalid_url";
            }
            ev.Ms = Now() - t0;
            return Emit(ev);
        }

        /// <summary>
        /// Opted out: ask only where a short link goes (POST /v1/lookup records nothing; engine ADR 0083). Key + host +
        /// path, no query; no open report, no tap kept, no retry. An engine without it (404) or no network: "disabled".
        /// </summary>
        private async Task LookupOnly(LinkEvent ev, string raw)
        {
            Dictionary<string, object?> json;
            try
            {
                var url = StraitCore.ReportUrl(raw);
                int q = url.IndexOf('?');
                var res = await Call("POST", "/v1/lookup", new List<KeyValuePair<string, object?>>
                {
                    Kv("publishableKey", _config.PublishableKey),
                    Kv("url", q < 0 ? url : url.Substring(0, q)),
                }, lookupOnly: true);
                json = res.Ok ? res.Json : new Dictionary<string, object?>();
            }
            catch { json = new Dictionary<string, object?>(); }
            bool matched = IsTrue(json, "matched");
            ev.Matched = matched;
            ev.Reason = matched ? null : (Str(json, "reason") ?? "disabled");
            if (matched) SetDestination(ev, Str(json, "longUrl"));
            ev.LinkId = Str(json, "linkId");
        }

        /// <summary>
        /// The deferred check. <paramref name="record"/> (the once-per-install run) sends the openId
        /// so the engine records this first open + install exactly once; the debug re-check sends
        /// record:false instead, so the engine adds no install.
        /// </summary>
        private async Task<LinkEvent> RunDeferred(bool record)
        {
            long t0 = Now();
            var id = StraitCore.NewOpenId(t0);
            if (!await IsEnabled())
                return new LinkEvent { Id = id, Kind = "deferred", Route = LinkRoutes.Fingerprint, AppState = LinkAppStates.Closed, Matched = false, Reason = "disabled", At = t0 };
            bool Quiet() => record && _directArrived;
            // B6: once a link is here, no start signal: its event will not follow (see below),
            // and a loading state would never end.
            if (!Quiet())
                Announce(new LinkStart { Id = id, Kind = "deferred", AppState = LinkAppStates.Closed, At = t0 });
            var ev = new LinkEvent { Id = id, Kind = "deferred", Route = LinkRoutes.Fingerprint, AppState = LinkAppStates.Closed, At = t0 };
            bool pasteHandoff = false;
            try
            {
                bool done = false;
                // B26: the raw Play referrer rides on the calls that record the install, so the install keeps its campaign.
                string? installReferrer = null;
                if (_config.Platform == "android")
                {
                    string? referrer = null;
                    try { if (_config.InstallReferrer != null) referrer = await _config.InstallReferrer(); }
                    catch { referrer = null; }
                    if (record) installReferrer = StraitCore.InstallReferrerField(referrer);
                    var linkId = StraitCore.ParseStraitLink(referrer);
                    if (linkId != null)
                    {
                        var referrerClick = StraitCore.ParseStraitClick(referrer);
                        var body = new List<KeyValuePair<string, object?>>
                        {
                            Kv("publishableKey", _config.PublishableKey),
                            Kv("linkId", linkId),
                            Kv("clickId", referrerClick),
                            Kv("platform", "android"),
                            Kv("sdkVersion", WireSdkVersion),
                        };
                        if (record) { body.Add(Kv("openId", id)); body.Add(Kv("at", t0)); }
                        else body.Add(Kv("record", false));
                        if (installReferrer != null) body.Add(Kv("installReferrer", installReferrer));
                        var res = await Answered("/v1/referrer", body);
                        if (IsTrue(res.Json, "matched"))
                        {
                            ev.Route = LinkRoutes.InstallReferrer;
                            ev.Matched = true;
                            SetDestination(ev, Str(res.Json, "longUrl"));
                            ev.LinkId = Str(res.Json, "linkId") ?? linkId;
                            if (record) NoteTap(StraitCore.ReplyClickId(Get(res.Json, "clickId"), referrerClick), t0, true);
                            done = true;
                        }
                    }
                }
                if (!done)
                {
                    var fields = new List<KeyValuePair<string, object?>>
                    {
                        Kv("publishableKey", _config.PublishableKey),
                        Kv("platform", _config.Platform),
                        Kv("sdkVersion", WireSdkVersion),
                    };
                    AddDevice(fields);
                    if (record) { fields.Add(Kv("openId", id)); fields.Add(Kv("at", t0)); }
                    else fields.Add(Kv("record", false)); // read only: the engine adds no install, open or webhook
                    if (installReferrer != null) fields.Add(Kv("installReferrer", installReferrer));
                    var res = await Answered("/v1/match", fields);
                    // The workspace's live iPhone choice (Dashboard Settings → iPhone installs). Read from this
                    // reply only, never stored, so the next check asks the engine again. Missing (older engine) = off.
                    pasteHandoff = Get(res.Json, "ios") is Dictionary<string, object?> ios && IsTrue(ios, "pasteHandoff");
                    // B24 (engine ADR 0101): asked over IPv6 and nothing found, the engine names its IPv4-only URL;
                    // ask once more there (same openId, same fields). Only a match there replaces the first answer.
                    var v4 = record && !IsTrue(res.Json, "matched") ? StraitCore.Ipv4MatchUrl(Get(res.Json, "ipv4Match")) : null;
                    if (v4 != null)
                    {
                        try
                        {
                            var again = await Answered(v4, fields);
                            if (IsTrue(again.Json, "matched")) res = again;
                        }
                        catch { /* the first answer stands */ }
                    }
                    bool matched = IsTrue(res.Json, "matched");
                    ev.Matched = matched;
                    ev.Reason = matched ? null : "no_match";
                    if (matched) SetDestination(ev, Str(res.Json, "longUrl"));
                    if (record && matched) NoteTap(StraitCore.ReplyClickId(Get(res.Json, "clickId")), t0, true);
                    ev.LinkId = Str(res.Json, "linkId");
                }
            }
            catch
            {
                ev.Route = LinkRoutes.Fingerprint;
                ev.Matched = false;
                ev.Reason = "network";
                ev.Url = null; ev.Path = null; ev.Params = null; ev.LinkId = null;
            }
            // B19: device matching first; the clipboard only when the engine answered without a match and said
            // the workspace has Paste handoff on, once per install, on iOS. No answer (reason "network") = the
            // choice is unknown, so the clipboard stays untouched and the check runs again next launch.
            // Same openId as the match, so the install is counted once. Not once a link is here: the result
            // won't be delivered, so the read would show iOS's paste prompt for nothing (B6).
            // Switched off meanwhile: no clipboard read (iOS would show its paste prompt to an opted-out person).
            if (!ev.Matched && record && pasteHandoff && _config.Platform == "ios" && !Quiet() && await IsEnabled())
            {
                var token = await HandoffTokenFromClipboard(() => Quiet() || SwitchedOff());
                if (token != null)
                {
                    try
                    {
                        var res = await Claim(token, id, t0);
                        if (IsTrue(res.Json, "matched")) ApplyClaim(ev, res, t0, true);
                        // Not claimable: keep the device match result.
                    }
                    catch
                    {
                        ev.Route = LinkRoutes.Clipboard;
                        ev.Matched = false;
                        ev.Reason = "network";
                        ev.Url = null; ev.Path = null; ev.Params = null; ev.LinkId = null;
                    }
                }
            }
            ev.Ms = Now() - t0;
            // B6: a link that arrived before or while this once-per-install check ran is what the
            // person wants now. The check's answer (a match, no_match or network) is returned but
            // not delivered: it would pull the app off that link's screen to a stale pre-install
            // destination. The engine has still counted (and attributed) the install.
            if (Quiet()) return ev;
            if (record && ev.Matched) lock (_gate) _lastLinkOpen = new LinkOpenMark(id, t0); // B29: the install's own link open
            return Emit(ev);
        }

        /// <summary>
        /// B19: detect (no prompt) whether the clipboard holds a web URL; only then read it (iOS shows the paste
        /// prompt) and keep a Strait handoff token. Null otherwise; clipboard failures never throw.
        /// <paramref name="skip"/> true after the detect (a link arrived meanwhile) = no read, no prompt.
        /// </summary>
        private async Task<string?> HandoffTokenFromClipboard(Func<bool> skip)
        {
            var clipboard = _config.Clipboard ?? IosStraitClipboard.Default;
            if (clipboard == null) return null;
            try
            {
                if (!await clipboard.HasProbableWebUrlAsync() || skip()) return null;
                return StraitCore.ParseHandoffUrl(await clipboard.ReadTextAsync(), _linkHosts);
            }
            catch { return null; }
        }

        /// <summary>POST /v1/handoff/claim. No answer, 429 or 5xx throws (= network).</summary>
        private Task<Response> Claim(string token, string openId, long at) =>
            Answered("/v1/handoff/claim", new List<KeyValuePair<string, object?>>
            {
                Kv("publishableKey", _config.PublishableKey),
                Kv("token", token),
                Kv("platform", "ios"),
                Kv("openId", openId),
                Kv("at", at),
                Kv("sdkVersion", WireSdkVersion),
            });

        private void ApplyClaim(LinkEvent ev, Response res, long t0, bool install = false)
        {
            ev.Route = LinkRoutes.Clipboard;
            ev.Matched = true;
            ev.Reason = null;
            SetDestination(ev, Str(res.Json, "longUrl"));
            ev.LinkId = Str(res.Json, "linkId");
            NoteTap(StraitCore.ReplyClickId(Get(res.Json, "clickId")), t0, install);
        }

        /// <summary>Like <see cref="Call"/>, but no answer, 429 or 5xx throws (= try again next launch).</summary>
        private async Task<Response> Answered(string path, List<KeyValuePair<string, object?>> body)
        {
            var res = await Call("POST", path, body);
            if (StraitCore.ShouldRetryReport(res.Status)) throw new HttpRequestException("HTTP " + res.Status);
            return res;
        }

        // ------------------------------------------------------------------ open reports (B14)

        /// <summary>One app open as reported to POST /v1/open. Null values are left out of the JSON.</summary>
        private static Dictionary<string, object?> NewReport(string openId, string kind, string route, string appState,
            string platform, string? url, string? clickId, bool matched, bool firstLaunch, long at) =>
            new Dictionary<string, object?>
            {
                ["openId"] = openId, ["kind"] = kind, ["route"] = route, ["appState"] = appState,
                ["platform"] = platform, ["url"] = url, ["clickId"] = clickId, ["linkId"] = null,
                ["matched"] = matched, ["reason"] = null, ["firstLaunch"] = firstLaunch, ["at"] = at,
                ["sdkVersion"] = WireSdkVersion, // queued with the report: a saved report keeps the version it was made with
            };

        private async Task<T> Serial<T>(Func<Task<T>> fn)
        {
            await _queueLock.WaitAsync();
            try { return await fn(); }
            finally { _queueLock.Release(); }
        }

        private async Task<List<Dictionary<string, object?>>> ReadQueue()
        {
            var q = new List<Dictionary<string, object?>>();
            try
            {
                var text = await _storage.GetItemAsync(QueueKey);
                if (StraitJson.Parse(text ?? "[]") is List<object?> items)
                    foreach (var item in items)
                        if (item is Dictionary<string, object?> r)
                        {
                            // B18: reports saved by an older SDK may hold a full URL; strip it here so the
                            // next write leaves no query or fragment on the device.
                            if (r.TryGetValue("url", out var u) && u is string us) r["url"] = StraitCore.ReportUrl(us);
                            q.Add(r);
                        }
            }
            catch { /* unreadable → empty */ }
            return q;
        }

        private async Task WriteQueue(List<Dictionary<string, object?>> q)
        {
            try
            {
                var sb = new StringBuilder();
                StraitJson.WriteValue(sb, q, 0);
                await _storage.SetItemAsync(QueueKey, sb.ToString());
            }
            catch { /* best effort */ }
        }

        private static long AtOf(Dictionary<string, object?> r) =>
            r.TryGetValue("at", out var v) ? v switch { long l => l, int i => i, double d => (long)d, _ => 0 } : 0;

        private List<Dictionary<string, object?>> Prune(List<Dictionary<string, object?>> q) => StraitCore.PruneOpenQueue(q, Now(), AtOf);

        private Task Enqueue(Dictionary<string, object?> report) =>
            Serial(async () =>
            {
                if (!await IsEnabled()) return false;
                var q = await ReadQueue();
                q.Add(report);
                await WriteQueue(Prune(q));
                return true;
            });

        private static bool IsEvent(Dictionary<string, object?> r) => r.TryGetValue("type", out var t) && t as string == "event";
        private static bool IsReturn(Dictionary<string, object?> r) => r.TryGetValue("type", out var t) && t as string == "return";
        private static bool IsScreen(Dictionary<string, object?> r) => r.TryGetValue("type", out var t) && t as string == "screen";

        /// <summary>B29: the queue still holds the open (any entry but a screen note) with this openId.</summary>
        private static bool HoldsOpen(List<Dictionary<string, object?>> q, object? openId)
        {
            foreach (var r in q)
                if (!IsScreen(r) && r.TryGetValue("openId", out var id) && id is string s && s == openId as string) return true;
            return false;
        }

        /// <summary>
        /// POST /v1/open (or /v1/event for a saved event, B13a); the HTTP status, or null when there was no answer.
        /// A 429/5xx starts or extends the queue's backoff hold (C1); any other answer ends it.
        /// </summary>
        private async Task<int?> SendReport(Dictionary<string, object?> report)
        {
            try
            {
                var body = new List<KeyValuePair<string, object?>> { Kv("publishableKey", _config.PublishableKey) };
                Response res;
                if (IsEvent(report))
                {
                    foreach (var kv in report) if (kv.Key != "publishableKey" && kv.Key != "type" && kv.Key != "at") body.Add(kv);
                    res = await Call("POST", "/v1/event", body);
                }
                else if (IsReturn(report))
                {
                    // B28: nothing but the note (no device class).
                    foreach (var kv in report) if (kv.Key != "publishableKey" && kv.Key != "type") body.Add(kv);
                    res = await Call("POST", "/v1/open", body);
                }
                else if (IsScreen(report))
                {
                    // B29: nothing but the note, no device class.
                    foreach (var kv in report) if (kv.Key != "publishableKey" && kv.Key != "type") body.Add(kv);
                    res = await Call("POST", "/v1/open", body);
                }
                else
                {
                    foreach (var kv in report) if (kv.Key != "publishableKey" && kv.Key != "deviceClass") body.Add(kv);
                    body.Add(Kv("deviceClass", DeviceClassValue())); // B14: added at send time, never queued
                    res = await Call("POST", "/v1/open", body);
                }
                double random;
                try { random = _random(); } catch { random = 0; }
                lock (_gate)
                {
                    if (StraitCore.ShouldRetryReport(res.Status)) _holdUntil = Now() + StraitCore.RetryDelayMs(++_failures, res.RetryAfter, random);
                    else { _failures = 0; _holdUntil = 0; }
                }
                return res.Status;
            }
            catch { return null; }
        }

        /// <summary>Report an open (or an event) now; keep it for retry if it doesn't get through. The HTTP status, or null. Never throws.</summary>
        private async Task<int?> Report(Dictionary<string, object?> report)
        {
            int? status = null;
            var answered = !IsEvent(report) && !IsScreen(report) && report.TryGetValue("openId", out var oid) && oid is string id
                ? OpenSending(id) : null;
            try
            {
                status = await SendReport(report);
                if (StraitCore.ShouldRetryReport(status)) await Enqueue(report);
                else _ = Flush(); // the network works: send anything saved earlier
            }
            catch { /* never throw */ }
            finally { answered?.Invoke(); }
            return status;
        }

        /// <summary>Send the saved reports in order; stop at the first one that gets no answer, a 429 or a 5xx. Nothing while held (C1).</summary>
        private Task Flush()
        {
            TaskCompletionSource<bool> done;
            lock (_gate)
            {
                if (_flushing != null && !_flushing.IsCompleted) return _flushing; // one flush at a time
                done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _flushing = done.Task;
            }
            _ = FlushCore(done);
            return done.Task;
        }

        private async Task FlushCore(TaskCompletionSource<bool> done)
        {
            try
            {
                await Serial(async () =>
                {
                    if (!await IsEnabled()) return false;
                    lock (_gate) if (Now() < _holdUntil) return true; // C1: the server asked us to wait
                    var keep = new List<Dictionary<string, object?>>();
                    bool stop = false;
                    var queue = Prune(await ReadQueue());
                    for (int i = 0; i < queue.Count; i++)
                    {
                        var rep = queue[i];
                        // Once one gets no answer, a 429 or a 5xx, keep the rest for later.
                        // B29: a screen note waits while its open is still queued.
                        if (stop || (IsScreen(rep) && rep.TryGetValue("openId", out var oid)
                                && (HoldsOpen(keep, oid) || HoldsOpen(queue.GetRange(i + 1, queue.Count - i - 1), oid))))
                        { keep.Add(rep); continue; }
                        stop = StraitCore.ShouldRetryReport(await SendReport(rep));
                        if (stop) keep.Add(rep);
                    }
                    await WriteQueue(keep);
                    return true;
                });
            }
            catch { /* never throw */ }
            finally { done.TrySetResult(true); }
        }

        /// <summary>
        /// B28: send the day 1 / 7 / 30 "came back" note when one is due. Marked sent first, inside the tap-write chain (a
        /// failed write sends nothing; a SetEnabled(false) clear is never undone); then reported like an open (queued and
        /// retried on no answer, 429 or 5xx). One check at a time; nothing while switched off. Never throws.
        /// </summary>
        private Task CheckReturn()
        {
            TaskCompletionSource<bool> done;
            lock (_gate)
            {
                if (_returnCheck != null && !_returnCheck.IsCompleted) return _returnCheck;
                done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _returnCheck = done.Task;
            }
            _ = Run();
            return done.Task;

            async Task Run()
            {
                try
                {
                    if (_config.WebBuild || !await IsEnabled()) return;
                    Task<Dictionary<string, object?>?> mark;
                    lock (_tapGate) { mark = Mark(_tapWrite); _tapWrite = mark; }
                    var note = await mark;
                    if (note != null && await IsEnabled()) await Report(note);
                }
                catch { /* never throw */ }
                finally { done.TrySetResult(true); }
            }

            async Task<Dictionary<string, object?>?> Mark(Task prev)
            {
                try { await prev; } catch { }
                try
                {
                    if (!await IsEnabled()) return null;
                    var stored = await _storage.GetItemAsync(InstallTapKey);
                    long now = Now();
                    var note = StraitCore.ReturnNote(stored, now);
                    var tap = StraitCore.InstallTap(stored);
                    if (note == null || tap == null) return null;
                    tap.Value.Sent.Add(note.Day);
                    await _storage.SetItemAsync(InstallTapKey, StraitCore.InstallTapValue(note.ClickId, tap.Value.At, tap.Value.Sent));
                    return new Dictionary<string, object?>
                    {
                        ["type"] = "return", ["openId"] = note.OpenId, ["kind"] = "return", ["day"] = note.Day, ["clickId"] = note.ClickId,
                        ["platform"] = _config.Platform, ["at"] = now, ["sdkVersion"] = WireSdkVersion,
                    };
                }
                catch { return null; } // the mark was not written: send nothing
            }
        }

        private void AddDevice(List<KeyValuePair<string, object?>> fields)
        {
            DeviceFields? d = null;
            try { d = _config.DeviceFields?.Invoke(); } catch { d = null; }
            if (d == null) return;
            fields.Add(Kv("screenWidth", d.ScreenWidth));
            fields.Add(Kv("pixelRatio", d.PixelRatio));
            fields.Add(Kv("language", d.Language));
            fields.Add(Kv("timezone", d.Timezone));
        }

        private struct Response
        {
            public bool Ok;
            public int Status;
            public Dictionary<string, object?> Json;
            public string? RetryAfter;
        }

        /// <summary>
        /// Every engine call goes through here (Doctor's public-file GET aside): while opted out nothing leaves the
        /// device, except <paramref name="lookupOnly"/> (/v1/lookup: where a short link goes, recorded nowhere).
        /// Throws on transport failure (and when opted out); an unparseable body becomes an empty object.
        /// </summary>
        private async Task<Response> Call(string method, string path, List<KeyValuePair<string, object?>>? body, bool lookupOnly = false)
        {
            if (!lookupOnly && !await IsEnabled()) throw new InvalidOperationException("disabled");
            var json = body == null ? null : StraitJson.Serialize(body);
            int status; string text; string? retryAfter = null;
            // `path` on the endpoint, or an absolute URL (the engine's IPv4-only match URL, B24).
            var url = path.StartsWith("https://", StringComparison.Ordinal) ? path : _base + path;
            if (_transport is IStraitRetryAfterTransport t) (status, text, retryAfter) = await t.SendWithRetryAfterAsync(method, url, json);
            else (status, text) = await _transport.SendAsync(method, url, json);
            return new Response { Ok = status >= 200 && status < 300, Status = status, Json = StraitJson.ParseObjectOrEmpty(text), RetryAfter = retryAfter };
        }

        private static void SetDestination(LinkEvent ev, string? url)
        {
            if (string.IsNullOrEmpty(url)) return;
            ev.Url = url;
            var p = StraitCore.SplitUrl(url);
            if (p != null) { ev.Path = p.Path; ev.Params = p.Params; }
        }

        private void Announce(LinkStart s)
        {
            Action<LinkStart>[] ls;
            lock (_gate) ls = _startListeners.ToArray();
            foreach (var cb in ls) SafeInvoke(cb, s);
        }

        private LinkEvent Emit(LinkEvent e)
        {
            Action<LinkEvent>[] ls;
            lock (_gate) { _events.Add(e); ls = _listeners.ToArray(); }
            foreach (var cb in ls) SafeInvoke(cb, e);
            return e;
        }

        /// <summary>A throwing subscriber must not break link handling or other subscribers.</summary>
        private static void SafeInvoke<T>(Action<T> cb, T arg)
        {
            try { cb(arg); } catch { /* subscriber bug; swallow */ }
        }

        private static KeyValuePair<string, object?> Kv(string k, object? v) => new KeyValuePair<string, object?>(k, v);

        /// <summary>"phone" or "tablet" from <see cref="StraitConfig.DeviceClass"/>, else null (left out of the JSON).</summary>
        private string? DeviceClassValue()
        {
            try
            {
                var dc = _config.DeviceClass?.Invoke();
                return dc == "phone" || dc == "tablet" ? dc : null;
            }
            catch { return null; }
        }

        private static bool IsTrue(Dictionary<string, object?> j, string key) =>
            j.TryGetValue(key, out var v) && v is bool b && b;

        private static object? Get(Dictionary<string, object?> j, string key) =>
            j.TryGetValue(key, out var v) ? v : null;

        private static string? Str(Dictionary<string, object?> j, string key) =>
            j.TryGetValue(key, out var v) && v is string s ? s : null;
    }
}
