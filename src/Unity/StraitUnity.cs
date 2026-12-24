#nullable enable
using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Strait
{
    /// <summary>
    /// The Unity side of the SDK (docs/adr/0002-unity-native-bridges.md, ledger GAP-19): the native Android and iOS
    /// bridges a game needs for direct and deferred links, shipped in the package instead of copied from the README.
    /// <code>
    /// var client = new StraitClient(StraitUnity.Config("st_pub_live_…", "https://&lt;your-handle&gt;.strait.link"));
    /// client.OnLink += e => { if (e.Matched) Route(e.Path, e.Params); };
    /// await StraitUnity.Connect(client);   // launch link, links while running, lifecycle, then the deferred check
    /// </code>
    /// The C# client (<see cref="StraitClient"/>) stays the one link engine on every platform: it is the one checked
    /// against the shared contract vectors. This class only reads what Unity has no API for.
    /// </summary>
    public static class StraitUnity
    {
        /// <summary>
        /// A <see cref="StraitConfig"/> with every native bridge wired: <see cref="StraitPlayerPrefsStore"/> storage,
        /// the platform, device fields for the deferred match (B8, B17), phone or tablet (B14), the install time (B6a)
        /// and, on Android, the Play Install Referrer (B7, B26). Change any property before creating the client.
        /// </summary>
        public static StraitConfig Config(string publishableKey, string endpoint) => new StraitConfig
        {
            PublishableKey = publishableKey,
            Endpoint = endpoint,
            Storage = new StraitPlayerPrefsStore(),
            Platform = Application.platform == RuntimePlatform.Android ? "android"
                     : Application.platform == RuntimePlatform.IPhonePlayer ? "ios" : "other",
            DeviceFields = DeviceFields,
            DeviceClass = DeviceClass,
            InstallTime = InstallTime,
            InstallReferrer = Application.platform == RuntimePlatform.Android ? PlayInstallReferrer : (Func<Task<string?>>?)null,
        };

        /// <summary>
        /// Routes every link to <paramref name="client"/>: links that arrive while the game runs
        /// (<c>Application.deepLinkActivated</c>), app-state changes (a hidden <see cref="StraitLifecycle"/> object kept
        /// across scenes), then <c>Start</c> with the link that launched the game (<c>Application.absoluteURL</c>) and the
        /// once-per-install deferred check. Call once, from the main thread, after subscribing to <c>OnLink</c>
        /// (past events are replayed anyway).
        /// </summary>
        public static Task Connect(StraitClient client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            Application.deepLinkActivated += url => _ = client.HandleUrl(url);
            var go = new GameObject("Strait");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<StraitLifecycle>().Client = client;
            return client.Start(Application.absoluteURL);
        }

        /// <summary>
        /// Device fields for the deferred match. The values must match what the browser saw at the tap: CSS
        /// screen.width (portrait), devicePixelRatio, the locale and the IANA time zone (not <c>Screen.width</c>, which
        /// follows render scaling and orientation). Null in the editor and on desktop (the match request then omits them).
        /// </summary>
        public static DeviceFields? DeviceFields()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var res = activity.Call<AndroidJavaObject>("getResources");
            using var dm = res.Call<AndroidJavaObject>("getDisplayMetrics");
            float density = dm.Get<float>("density");
            using var locale = new AndroidJavaClass("java.util.Locale").CallStatic<AndroidJavaObject>("getDefault");
            using var tz = new AndroidJavaClass("java.util.TimeZone").CallStatic<AndroidJavaObject>("getDefault");
            return new DeviceFields
            {
                ScreenWidth = StraitCore.PortraitScreenWidth(Display.main.systemWidth / density, Display.main.systemHeight / density),
                PixelRatio = density,
                Language = locale.Call<string>("toLanguageTag"),
                Timezone = tz.Call<string>("getID"),
            };
#elif UNITY_IOS && !UNITY_EDITOR
            return new DeviceFields
            {
                ScreenWidth = StraitCore.BrowserScreenWidth(StraitDevice_ScreenPortraitWidth()),
                PixelRatio = StraitDevice_ScreenScale(),
                Language = StraitDevice_Language(),
                Timezone = StraitDevice_Timezone(),
            };
#else
            return null;
#endif
        }

        /// <summary>"phone" or "tablet" for open reports (B14): iPadOS Safari sends a Mac user agent, so only the game can say iPad.</summary>
        public static string? DeviceClass()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var res = activity.Call<AndroidJavaObject>("getResources");
            using var conf = res.Call<AndroidJavaObject>("getConfiguration");
            return StraitCore.DeviceClassForSize(conf.Get<int>("smallestScreenWidthDp")); // >= 600 dp = tablet
#elif UNITY_IOS && !UNITY_EDITOR
            return StraitCore.DeviceClassForModel(SystemInfo.deviceModel);              // "iPad13,4" -> tablet
#else
            return null;
#endif
        }

        /// <summary>
        /// The game's install time in Unix ms (B6a): PlayerPrefs comes back from Android Auto Backup and iPhone backups,
        /// and with it the "deferred check done" flag; a changed install time tells the SDK this is a new install.
        /// Android: PackageInfo.firstInstallTime. iOS (no install-time API): a marker file in a backup-excluded
        /// Library/Application Support/Strait folder. A throw is fine: the SDK treats it as unknown.
        /// </summary>
        public static long? InstallTime()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var pm = activity.Call<AndroidJavaObject>("getPackageManager");
            using var info = pm.Call<AndroidJavaObject>("getPackageInfo", activity.Call<string>("getPackageName"), 0);
            return info.Get<long>("firstInstallTime");
#elif UNITY_IOS && !UNITY_EDITOR
            // persistentDataPath is <app>/Documents; Library is its sibling. The time is kept inside the file.
            var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.persistentDataPath) ?? "", "Library", "Application Support", "Strait");
            var file = System.IO.Path.Combine(dir, "install-time");
            // An unreadable marker is unknown (the flag alone), never a new time: a new time would count a reinstall.
            if (System.IO.File.Exists(file)) return long.TryParse(System.IO.File.ReadAllText(file), out var saved) ? saved : (long?)null;
            System.IO.Directory.CreateDirectory(dir);
            UnityEngine.iOS.Device.SetNoBackupFlag(dir);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var tmp = file + ".tmp"; // written whole, then renamed: a kill mid-write leaves no half marker
            System.IO.File.WriteAllText(tmp, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
            System.IO.File.Move(tmp, file);
            UnityEngine.iOS.Device.SetNoBackupFlag(file);
            return now;
#else
            return null;
#endif
        }

        /// <summary>
        /// Android: the raw Play Install Referrer (B7, B26) through Google's Install Referrer library
        /// (<c>com.android.installreferrer:installreferrer:2.2</c>, added by EDM4U from this package's
        /// <c>Editor/StraitDependencies.xml</c>, or by your <c>mainTemplate.gradle</c>). Null when the library is missing,
        /// the Play Store doesn't answer within 5 seconds, or elsewhere: the SDK then asks <c>/v1/match</c>. Never throws.
        /// </summary>
        public static async Task<string?> PlayInstallReferrer()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var tcs = new TaskCompletionSource<string?>();
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var builder = new AndroidJavaClass("com.android.installreferrer.api.InstallReferrerClient")
                    .CallStatic<AndroidJavaObject>("newBuilder", activity);
                var client = builder.Call<AndroidJavaObject>("build");
                client.Call("startConnection", new ReferrerListener(client, tcs));
            }
            catch
            {
                return null; // the library is not in the build (see the README), or the Play Store is missing
            }
            var done = await Task.WhenAny(tcs.Task, Task.Delay(5000));
            return done == tcs.Task ? tcs.Task.Result : null;
#else
            await Task.CompletedTask;
            return null;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private sealed class ReferrerListener : AndroidJavaProxy
        {
            private readonly AndroidJavaObject _client;
            private readonly TaskCompletionSource<string?> _tcs;

            public ReferrerListener(AndroidJavaObject client, TaskCompletionSource<string?> tcs)
                : base("com.android.installreferrer.api.InstallReferrerStateListener")
            {
                _client = client;
                _tcs = tcs;
            }

            // Called by Java on its own thread; the awaiting code resumes on Unity's main thread.
            public void onInstallReferrerSetupFinished(int responseCode)
            {
                try
                {
                    if (responseCode != 0) { _tcs.TrySetResult(null); return; } // 0 = InstallReferrerResponse.OK
                    using var details = _client.Call<AndroidJavaObject>("getInstallReferrer");
                    _tcs.TrySetResult(details.Call<string>("getInstallReferrer"));
                }
                catch { _tcs.TrySetResult(null); }
                finally
                {
                    try { _client.Call("endConnection"); } catch { /* already closed */ }
                }
            }

            public void onInstallReferrerServiceDisconnected() => _tcs.TrySetResult(null);
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        // Plugins/iOS/StraitDevice.mm. Prefixed names, so a copy of the 0.9.x Quick start sample's StraitDevice.mm
        // (symbols _StraitScreenScale, ...) can stay in the game without a duplicate-symbol link error.
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern float StraitDevice_ScreenPortraitWidth();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern float StraitDevice_ScreenScale();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern string StraitDevice_Language();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern string StraitDevice_Timezone();
#endif
    }

    /// <summary>Keeps the deferred-check flag, the consent answer and unsent open reports across launches (PlayerPrefs).</summary>
    public sealed class StraitPlayerPrefsStore : IKeyValueStore
    {
        public Task<string?> GetItemAsync(string key) =>
            Task.FromResult<string?>(PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null);

        public Task SetItemAsync(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
            return Task.CompletedTask;
        }
    }
}
