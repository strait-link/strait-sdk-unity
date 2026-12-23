using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("Strait.Signature.Tests")]

namespace Strait
{
    /// <summary>How the app received a link (wire values, identical across SDKs).</summary>
    public static class LinkRoutes
    {
        public const string AppLink = "app_link";
        public const string CustomScheme = "custom_scheme";
        public const string InstallReferrer = "install_referrer";
        public const string Fingerprint = "fingerprint";
        /// <summary>iPhone clipboard boost: a Strait handoff link claimed exactly (contract B19).</summary>
        public const string Clipboard = "clipboard";
        /// <summary>The game opened from a push notification that carried the link (<c>StraitClient.HandlePushOpen</c>, B32).</summary>
        public const string Push = "push";
    }

    /// <summary>What the app was doing when a link arrived.</summary>
    public static class LinkAppStates
    {
        public const string Closed = "closed";
        public const string Background = "background";
        public const string Foreground = "foreground";
    }

    /// <summary>App lifecycle states fed to <see cref="AppStateTracker"/> / StraitClient.OnAppState.</summary>
    public static class AppLifecycle
    {
        public const string Active = "active";
        public const string Background = "background";
        public const string Inactive = "inactive";
    }

    /// <summary>Result of <see cref="StraitCore.SplitUrl"/>.</summary>
    public sealed class SplitUrlResult
    {
        public SplitUrlResult(string scheme, string host, string path, IReadOnlyDictionary<string, string> @params)
        {
            Scheme = scheme; Host = host; Path = path; Params = @params;
        }
        public string Scheme { get; }
        public string Host { get; }
        public string Path { get; }
        public IReadOnlyDictionary<string, string> Params { get; }
    }

    /// <summary>What <see cref="StraitClient.Start"/> does with the once-per-install flag (contract B6a, shared-spec ADR 0003).</summary>
    public sealed class FirstLaunchStateResult
    {
        public FirstLaunchStateResult(bool firstLaunch, bool clearFlag, string? storeInstallTime)
        {
            FirstLaunch = firstLaunch; ClearFlag = clearFlag; StoreInstallTime = storeInstallTime;
        }
        /// <summary>Run the once-per-install deferred check / count this launch as the install's first.</summary>
        public bool FirstLaunch { get; }
        /// <summary>Set <c>strait.deferredChecked</c> to "" first: the storage came back from another install.</summary>
        public bool ClearFlag { get; }
        /// <summary>Then write this to <c>strait.installTime</c> (null = leave it).</summary>
        public string? StoreInstallTime { get; }
    }

    /// <summary>The "came back" note due now (contract B28, <see cref="StraitCore.ReturnNote"/>).</summary>
    public sealed class ReturnNoteResult
    {
        public ReturnNoteResult(int day, string clickId, string openId) { Day = day; ClickId = clickId; OpenId = openId; }
        /// <summary>1, 7 or 30.</summary>
        public int Day { get; }
        /// <summary>The install's tap id, lower-case.</summary>
        public string ClickId { get; }
        /// <summary><c>r&lt;day&gt;-&lt;clickId&gt;</c>: a retry counts once.</summary>
        public string OpenId { get; }
    }

    /// <summary>What <see cref="StraitClient.SetUserId"/> sends with later events (contract B27, <see cref="StraitCore.UserIdField"/>).</summary>
    public sealed class UserIdFieldResult
    {
        public UserIdFieldResult(string userId, bool userIdHashed) { UserId = userId; UserIdHashed = userIdHashed; }
        /// <summary>The trimmed id, or the SHA-256 hex of an email / phone number.</summary>
        public string UserId { get; }
        /// <summary>True when <see cref="UserId"/> is a hash.</summary>
        public bool UserIdHashed { get; }
    }

    /// <summary>B29: the last link open the client reported, kept in memory only.</summary>
    internal sealed class LinkOpenMark
    {
        public LinkOpenMark(string openId, long at) { OpenId = openId; At = at; }
        public string OpenId { get; }
        public long At { get; }
    }

    /// <summary>B29: what a <c>ScreenShown</c> call sends.</summary>
    internal sealed class ScreenNoteResult
    {
        public ScreenNoteResult(string openId, string screen) { OpenId = openId; Screen = screen; }
        public string OpenId { get; }
        public string Screen { get; }
    }

    /// <summary>
    /// Result of <see cref="StraitCore.ClassifyUrl"/>. When <see cref="NeedsResolve"/> is true the
    /// URL is a Strait short link (ask /v1/resolve) and Url/Path/Params/ClickId are null.
    /// </summary>
    public sealed class ClassifiedUrl
    {
        public ClassifiedUrl(string route, bool needsResolve, string? url, string? path, IReadOnlyDictionary<string, string>? @params,
            string? clickId = null)
        {
            Route = route; NeedsResolve = needsResolve; Url = url; Path = path; Params = @params; ClickId = clickId;
        }
        public string Route { get; }
        public bool NeedsResolve { get; }
        public string? Url { get; }
        public string? Path { get; }
        public IReadOnlyDictionary<string, string>? Params { get; }
        /// <summary>Tap id from a Strait hand-off (removed from Url/Params), else null.</summary>
        public string? ClickId { get; }
    }

    /// <summary>
    /// Pure, platform-free link logic: a 1:1 port of sdk-react-native/src/core.ts.
    /// conformance-vectors.json is the cross-language contract (shared-spec/SDK-CONTRACT.md).
    /// Deliberately avoids System.Uri: its semantics differ from the reference (B12).
    /// </summary>
    public static class StraitCore
    {
        /// <summary>
        /// Screen width as a browser reports it (<c>screen.width</c>). Chrome rounds fractional
        /// logical widths UP (1080 px at 2.625 = 411.43 → 412). JS: <c>Math.ceil(w - 0.001)</c>.
        /// </summary>
        public static int BrowserScreenWidth(double logicalWidth)
        {
            return (int)Math.Ceiling(logicalWidth - 0.001);
        }

        /// <summary>
        /// The <c>screenWidth</c> device field (B17): the screen's SHORTER side, as a browser reports
        /// it. Safari's <c>screen.width</c> at the tap is the portrait width whatever the orientation,
        /// so a game first launched in landscape (844×390) still reports 390.
        /// </summary>
        public static int PortraitScreenWidth(double logicalWidth, double logicalHeight)
        {
            return BrowserScreenWidth(Math.Min(logicalWidth, logicalHeight));
        }

        /// <summary>
        /// The <c>deviceClass</c> sent with open reports (contract B14, engine ADR 0039), from the screen's
        /// shorter side in dp / logical px: "tablet" from 600 (Android's sw600dp rule), else "phone"; null when
        /// unknown (0, negative, NaN). On Android pass <c>Configuration.smallestScreenWidthDp</c>.
        /// </summary>
        public static string? DeviceClassForSize(double shortestSide)
        {
            if (double.IsNaN(shortestSide) || double.IsInfinity(shortestSide) || shortestSide <= 0) return null;
            return shortestSide >= 600 ? "tablet" : "phone";
        }

        /// <summary>
        /// The <c>deviceClass</c> on iOS from the hardware model (Unity <c>SystemInfo.deviceModel</c>, e.g.
        /// "iPad13,4"): "iPad…" → "tablet", "iPhone…" / "iPod…" → "phone", anything else → null. The model names
        /// the hardware, so an iPhone-only game on an iPad still says iPad.
        /// </summary>
        public static string? DeviceClassForModel(string? deviceModel)
        {
            if (deviceModel == null) return null;
            if (deviceModel.StartsWith("iPad", StringComparison.Ordinal)) return "tablet";
            if (deviceModel.StartsWith("iPhone", StringComparison.Ordinal) || deviceModel.StartsWith("iPod", StringComparison.Ordinal)) return "phone";
            return null;
        }

        // JS: /^([a-z][a-z0-9+.-]*):\/\/([^/?#]*)([^?#]*)(?:\?([^#]*))?/i
        // Explicit A-Z instead of IgnoreCase so .NET's Unicode case folding (e.g. KELVIN SIGN ~ k)
        // can't widen the match beyond what JS's /i accepts for ASCII.
        private static readonly Regex UrlRe = new Regex(
            @"^([A-Za-z][A-Za-z0-9+.\-]*)://([^/?#]*)([^?#]*)(?:\?([^#]*))?",
            RegexOptions.CultureInvariant);

        private static readonly Regex SchemePrefixRe = new Regex(
            @"^[A-Za-z][A-Za-z0-9+.\-]*://", RegexOptions.CultureInvariant);

        /// <summary>
        /// Split a URL without platform URL classes. Scheme and host are lower-cased; '+' and
        /// %-escapes in the query are decoded; the fragment is dropped. Null if not a URL.
        /// </summary>
        public static SplitUrlResult? SplitUrl(string? u)
        {
            if (u == null) return null;
            var m = UrlRe.Match(JsTrim(u));
            if (!m.Success) return null;
            var @params = new Dictionary<string, string>();
            var query = m.Groups[4].Success ? m.Groups[4].Value : "";
            foreach (var pair in query.Split('&'))
            {
                if (pair.Length == 0) continue;
                int i = pair.IndexOf('=');
                var k = i < 0 ? pair : pair.Substring(0, i);
                var v = i < 0 ? "" : pair.Substring(i + 1);
                @params[Decode(k)] = Decode(v); // later duplicates win, like the JS object
            }
            var path = m.Groups[3].Value;
            return new SplitUrlResult(
                m.Groups[1].Value.ToLowerInvariant(),
                m.Groups[2].Value.ToLowerInvariant(),
                path.Length == 0 ? "/" : path,
                @params);
        }

        // JS: /^[a-z0-9.-]+(:\d+)?$/i — ASCII-only classes and \z (.NET's \d and $ are wider).
        private static readonly Regex BareHostRe = new Regex(
            @"^[A-Za-z0-9.\-]+(:[0-9]+)?\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// The Strait short-link hosts: the endpoint's host plus each configured link host, given
        /// as a URL or a bare host ("go.hilltop.example", "localhost:3000"). Lower-cased, de-duplicated
        /// in order; blanks and anything with a path or spaces are ignored; ports are kept.
        /// </summary>
        public static IReadOnlyList<string> NormalizeLinkHosts(string? endpoint, IEnumerable<string?>? linkHosts = null)
        {
            var out_ = new List<string>();
            var all = new List<string?> { endpoint };
            if (linkHosts != null) all.AddRange(linkHosts);
            foreach (var h in all)
            {
                if (h == null) continue;
                var p = SplitUrl(h);
                string? host;
                if (p != null) host = p.Host;
                else
                {
                    var t = JsTrim(h);
                    host = BareHostRe.IsMatch(t) ? t.ToLowerInvariant() : null;
                }
                if (!string.IsNullOrEmpty(host) && !out_.Contains(host!)) out_.Add(host!);
            }
            return out_;
        }

        /// <summary>The longest Play install referrer the engine reads (engine ADR 0106); a longer one is not sent.</summary>
        public const int InstallReferrerMax = 4096;

        /// <summary>
        /// B26: the raw Play install referrer as sent in <c>installReferrer</c> on the calls that record the install:
        /// the string itself when 1..4096 characters, else null (not sent). The engine keeps only its five utm_* tags.
        /// </summary>
        public static string? InstallReferrerField(string? referrer) =>
            !string.IsNullOrEmpty(referrer) && referrer!.Length <= InstallReferrerMax ? referrer : null;

        /// <summary>The longest user id the SDK sends (after trimming, UTF-16 units); a longer one is not sent (engine ADR 0110).</summary>
        public const int UserIdMax = 128;

        /// <summary>
        /// B27 v16 (shared-spec ADR 0011): lower case per code point, no context, no language, so every runtime agrees:
        /// <c>İ</c> → <c>i̇</c> (i + U+0307; <c>ToLowerInvariant</c> leaves <c>İ</c> as it is) and <c>Σ</c> → <c>σ</c> first.
        /// </summary>
        internal static string LowerEmail(string s) => s.Replace("\u0130", "i\u0307").Replace('\u03A3', '\u03C3').ToLowerInvariant();

        /// <summary>
        /// B27 (shared-spec ADR 0009, ADR 0010): what <c>SetUserId(id)</c> sends with later events, or null (nothing sent).
        /// Trimmed; empty, longer than <see cref="UserIdMax"/> or holding a control character = null. An email (any
        /// <c>@</c>, <c>＠</c> or <c>﹫</c>) is sent as the SHA-256 hex of <see cref="LowerEmail"/> of it, a phone number
        /// (<see cref="PhoneNumberForm"/>) as the SHA-256 hex of its canonical form: hashed, the raw value never leaves the device.
        /// </summary>
        public static UserIdFieldResult? UserIdField(string? id)
        {
            if (id == null) return null;
            var t = JsTrim(id);
            if (t.Length == 0 || t.Length > UserIdMax) return null;
            if (t.IndexOf('@') >= 0 || t.IndexOf('\uFF20') >= 0 || t.IndexOf('\uFE6B') >= 0) return new UserIdFieldResult(Sha256Hex(LowerEmail(t)), true);
            var phone = PhoneNumberForm(t);
            if (phone != null) return new UserIdFieldResult(Sha256Hex(phone), true);
            foreach (var c in t) if (c < 0x20 || c == 0x7f) return null;
            return new UserIdFieldResult(t, false);
        }

        /// <summary>The zero of each run of ten decimal digits B27 reads: ASCII, Arabic-Indic, Eastern Arabic-Indic, Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada, Malayalam, full-width.</summary>
        private static readonly int[] DigitZeros = { 0x30, 0x660, 0x6F0, 0x966, 0x9E6, 0xA66, 0xAE6, 0xB66, 0xBE6, 0xC66, 0xCE6, 0xD66, 0xFF10 };

        /// <summary>Characters a written phone number may hold between its digits (B27 v15): spaces, dashes (incl. Japanese ー), dots, brackets, slashes, invisible marks.</summary>
        private static bool IsPhoneSeparator(int c) =>
            c == 0x20 || c == 0x28 || c == 0x29 || c == 0x2D || c == 0x2E || c == 0x2F || c == 0xA0 ||
            (c >= 0x2000 && c <= 0x2015) || (c >= 0x202A && c <= 0x202F) || c == 0x205F || c == 0x2060 || (c >= 0x2066 && c <= 0x2069) ||
            c == 0xAD || c == 0x61C || c == 0x30FC || c == 0xFF70 || c == 0x2212 || c == 0x3000 || c == 0xFEFF || c == 0xFF08 || c == 0xFF09 || (c >= 0xFF0D && c <= 0xFF0F);

        /// <summary>
        /// B27 v15 (shared-spec ADR 0010): the canonical form of a phone number, or null when <paramref name="t"/> is not one.
        /// After an optional <c>tel:</c> (any ASCII case), it may hold only decimal digits (any <see cref="DigitZeros"/> run),
        /// separators and one <c>+</c> / <c>＋</c> before the first digit, with 8-15 digits (8-17 when they start with the
        /// international <c>00</c> and there is no <c>+</c>). Form: <c>+</c> and the digits when written with <c>+</c>;
        /// <c>+</c> and the digits after <c>00</c>; else the digits (ASCII).
        /// </summary>
        public static string? PhoneNumberForm(string t)
        {
            var start = t.Length >= 4 && string.Equals(t.Substring(0, 4), "tel:", StringComparison.OrdinalIgnoreCase) ? 4 : 0;
            var plus = false;
            var digits = new StringBuilder();
            for (var i = start; i < t.Length; i++)
            {
                int c = t[i];
                var zero = -1;
                foreach (var z in DigitZeros) if (c >= z && c <= z + 9) { zero = z; break; }
                if (zero >= 0) digits.Append((char)('0' + c - zero));
                else if ((c == 0x2B || c == 0xFF0B) && !plus && digits.Length == 0) plus = true;
                else if (!IsPhoneSeparator(c)) return null;
            }
            var d = digits.ToString();
            var zeroZero = !plus && d.StartsWith("00", StringComparison.Ordinal);
            if (d.Length < 8 || d.Length > (zeroZero ? 17 : 15)) return null;
            return plus ? "+" + d : zeroZero ? "+" + d.Substring(2) : d;
        }

        /// <summary>SHA-256 of the UTF-8 bytes of <paramref name="s"/>, lower-case hex.</summary>
        private static string Sha256Hex(string s)
        {
            byte[] hash;
            using (var sha = SHA256.Create()) hash = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            var sb = new StringBuilder(64);
            foreach (var b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>The strait_link id inside a Play Install Referrer string, or null.</summary>
        public static string? ParseStraitLink(string? referrer) => ReferrerParam(referrer, "strait_link");

        /// <summary>
        /// The tap id (strait_click) inside a Play Install Referrer string, or null.
        /// Joins the install to the exact tap that sent the user to the store.
        /// </summary>
        public static string? ParseStraitClick(string? referrer)
        {
            var v = ReferrerParam(referrer, "strait_click");
            return v != null && ClickIdRe.IsMatch(v) ? v : null;
        }

        private static string? ReferrerParam(string? referrer, string key)
        {
            if (string.IsNullOrEmpty(referrer)) return null;
            foreach (var pair in referrer!.Split('&'))
            {
                int i = pair.IndexOf('=');
                if (i < 0 || pair.Substring(0, i) != key) continue;
                var v = Decode(pair.Substring(i + 1));
                return v.Length == 0 ? null : v; // first match wins, even if empty
            }
            return null;
        }

        // JS: /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i — a tap id as Strait issues it (uuid).
        private static readonly Regex ClickIdRe = new Regex(
            @"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// Remove every <c>strait_click</c> parameter from a URL's query, keeping the rest of the URL
        /// byte-for-byte (fragment included). Returns the cleaned URL and the tap id (lower-cased;
        /// null when absent or malformed). The app never sees the tap id.
        /// </summary>
        public static (string Url, string? ClickId) TakeClickId(string raw)
        {
            var s = JsTrim(raw);
            int hash = s.IndexOf('#');
            var beforeHash = hash < 0 ? s : s.Substring(0, hash);
            var frag = hash < 0 ? "" : s.Substring(hash);
            int q = beforeHash.IndexOf('?');
            if (q < 0) return (s, null);
            string? clickId = null;
            var kept = new List<string>();
            foreach (var pair in beforeHash.Substring(q + 1).Split('&'))
            {
                int i = pair.IndexOf('=');
                if (Decode(i < 0 ? pair : pair.Substring(0, i)) != "strait_click") { kept.Add(pair); continue; }
                var v = Decode(i < 0 ? "" : pair.Substring(i + 1));
                if (ClickIdRe.IsMatch(v)) clickId = v.ToLowerInvariant();
            }
            var query = string.Join("&", kept);
            return (beforeHash.Substring(0, q) + (query.Length > 0 ? "?" + query : "") + frag, clickId);
        }

        /// <summary>
        /// The deep link inside an old Firebase Dynamic Links long link (contract B22):
        /// <c>https://&lt;x&gt;.page.link/?link=&lt;url&gt;&amp;…</c> → <c>&lt;url&gt;</c>. Only on a
        /// <c>*.page.link</c> host, only at the root path, only when <c>link</c> is an absolute http(s)
        /// URL with a host. Anything else → null (a page.link short link is resolved by the engine).
        /// </summary>
        public static string? PageLinkLongLink(SplitUrlResult p)
        {
            if (!p.Host.EndsWith(".page.link", StringComparison.Ordinal) || (p.Path != "/" && p.Path != "")) return null;
            if (!p.Params.TryGetValue("link", out var link) || string.IsNullOrEmpty(link)) return null;
            var inner = SplitUrl(link);
            if (inner == null || (inner.Scheme != "https" && inner.Scheme != "http") || inner.Host.Length == 0) return null;
            return JsTrim(link);
        }

        /// <summary>
        /// What a URL handed to the app means:
        /// https on a Strait link host → short link (needs /v1/resolve), except an FDL long link on a
        /// <c>*.page.link</c> link host (B22): its <c>link=</c> value IS the destination, read on the
        /// device with no network call;
        /// other https → it IS the destination;
        /// yourapp://host/path (browser hand-off) → destination https://host/path.
        /// A <c>strait_click</c> tap id is removed from the destination and returned apart.
        /// Null for anything that isn't a URL.
        /// </summary>
        public static ClassifiedUrl? ClassifyUrl(string? raw, IEnumerable<string> linkHosts)
        {
            var p0 = SplitUrl(raw);
            if (p0 == null) return null;
            bool isWeb = p0.Scheme == "https" || p0.Scheme == "http";
            if (isWeb)
            {
                foreach (var h in linkHosts)
                {
                    if (h != null && h.ToLowerInvariant() == p0.Host)
                    {
                        var longLink = PageLinkLongLink(p0);
                        if (longLink != null)
                        {
                            var inner = ClassifyUrl(longLink, Array.Empty<string>());
                            if (inner != null && !inner.NeedsResolve)
                                return new ClassifiedUrl(LinkRoutes.AppLink, false, inner.Url, inner.Path, inner.Params, inner.ClickId);
                        }
                        return new ClassifiedUrl(LinkRoutes.AppLink, true, null, null, null);
                    }
                }
            }
            var (clean, clickId) = TakeClickId(raw!);
            var p = SplitUrl(clean)!;
            var url = isWeb ? clean : SchemePrefixRe.Replace(clean, "https://", 1);
            return new ClassifiedUrl(isWeb ? LinkRoutes.AppLink : LinkRoutes.CustomScheme, false, url, p.Path, p.Params, clickId);
        }

        /// <summary>Open reports waiting to be sent are kept at most this long (7 days)…</summary>
        public const long OpenQueueMaxAgeMs = 7L * 24 * 60 * 60 * 1000;
        /// <summary>…and at most this many (oldest dropped first).</summary>
        public const int OpenQueueMax = 100;

        /// <summary>
        /// Prune a pending-report queue: drop reports older than <see cref="OpenQueueMaxAgeMs"/> (by
        /// their <paramref name="at"/>), then keep the newest <see cref="OpenQueueMax"/>. Order is kept.
        /// </summary>
        public static List<T> PruneOpenQueue<T>(IEnumerable<T> queue, long now, Func<T, long> at)
        {
            var recent = new List<T>();
            foreach (var r in queue) if (now - at(r) <= OpenQueueMaxAgeMs) recent.Add(r);
            return recent.Count > OpenQueueMax ? recent.GetRange(recent.Count - OpenQueueMax, OpenQueueMax) : recent;
        }

        /// <summary>B29: how long after a link open the game can confirm the screen it opened.</summary>
        public const long ScreenWindowMs = 30_000;

        /// <summary>
        /// The screen note for the last link open (contract B29), or null: <paramref name="name"/> is 1-64 of
        /// <c>A-Z a-z 0-9 _ . : / -</c> exactly (no trimming), <paramref name="last"/> has a non-empty openId, and
        /// <paramref name="now"/> is 0 to <see cref="ScreenWindowMs"/> after it.
        /// </summary>
        internal static ScreenNoteResult? ScreenNote(string? name, LinkOpenMark? last, long now)
        {
            if (name == null || name.Length < 1 || name.Length > 64 || last == null || string.IsNullOrEmpty(last.OpenId)) return null;
            foreach (var ch in name)
                if (!((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || "_.:/-".IndexOf(ch) >= 0)) return null;
            long age = now - last.At;
            return age >= 0 && age <= ScreenWindowMs ? new ScreenNoteResult(last.OpenId, name) : null;
        }

        /// <summary>Conversion events carry the tap id of the most recent attributed link open for this long (7 days, contract B15).</summary>
        public const long AttributionWindowMs = 7L * 24 * 60 * 60 * 1000;

        /// <summary>Storage value for the remembered tap (key <c>strait.lastTap</c>): <c>{"clickId":…,"at":&lt;epoch ms&gt;}</c>.</summary>
        public static string RememberTap(string clickId, long at) =>
            StraitJson.Serialize(new[]
            {
                new KeyValuePair<string, object?>("clickId", clickId.ToLowerInvariant()),
                new KeyValuePair<string, object?>("at", at),
            });

        /// <summary>
        /// The <c>clickId</c> a conversion event sends (contract B15): a non-empty <paramref name="explicitClickId"/>
        /// wins; otherwise the remembered tap (<paramref name="stored"/>, see <see cref="RememberTap"/>) when it is a
        /// valid tap id opened at most <see cref="AttributionWindowMs"/> before <paramref name="now"/> (and not after
        /// it). Anything unreadable means no tap (null).
        /// </summary>
        public static string? EventClickId(string? stored, long now, string? explicitClickId = null)
        {
            if (!string.IsNullOrEmpty(explicitClickId)) return explicitClickId;
            if (string.IsNullOrEmpty(stored)) return null;
            object? parsed;
            try { parsed = StraitJson.Parse(stored!); }
            catch (Exception) { return null; }
            if (!(parsed is Dictionary<string, object?> tap)) return null;
            if (!tap.TryGetValue("clickId", out var c) || !(c is string clickId) || !ClickIdRe.IsMatch(clickId)) return null;
            if (!tap.TryGetValue("at", out var a)) return null;
            double at;
            switch (a)
            {
                case double d: at = d; break;
                case long l: at = l; break;
                case int i: at = i; break;
                default: return null;
            }
            if (double.IsNaN(at) || double.IsInfinity(at)) return null;
            double age = now - at;
            return age >= 0 && age <= AttributionWindowMs ? clickId.ToLowerInvariant() : null;
        }

        /// <summary>
        /// The tap id to remember after an attributed open the engine answered (contract B16): the reply's
        /// <c>clickId</c> when it is a valid tap id (lower-cased); else <paramref name="fallback"/> when valid (a tap
        /// id the SDK already knew, e.g. the Play referrer's — so an older engine that returns none keeps B15); else
        /// null, which forgets the remembered tap (the newer touch wins).
        /// </summary>
        public static string? ReplyClickId(object? reply, string? fallback = null)
        {
            if (reply is string r && ClickIdRe.IsMatch(r)) return r.ToLowerInvariant();
            if (fallback != null && ClickIdRe.IsMatch(fallback)) return fallback.ToLowerInvariant();
            return null;
        }

        /// <summary>B28: the days after the install that send a "came back" note.</summary>
        public static readonly int[] ReturnDays = { 1, 7, 30 };
        /// <summary>A day in ms (B28).</summary>
        public const long DayMs = 24L * 60 * 60 * 1000;

        /// <summary>Storage value for the install's tap (key <c>strait.installTap</c>, B28): <c>{"clickId":…,"at":&lt;epoch ms&gt;,"sent":[…]}</c>.</summary>
        public static string InstallTapValue(string clickId, double at, IEnumerable<int>? sent = null) =>
            StraitJson.Serialize(new[]
            {
                new KeyValuePair<string, object?>("clickId", clickId.ToLowerInvariant()),
                new KeyValuePair<string, object?>("at", at),
                new KeyValuePair<string, object?>("sent", new List<int>(sent ?? Array.Empty<int>())),
            });

        /// <summary>
        /// The "came back" note due now (contract B28), or null: the install tap (<paramref name="stored"/>, see
        /// <see cref="InstallTapValue"/>) is readable, <c>day</c> = whole days since the install open is 1, 7 or 30, and
        /// that day was not sent yet. At most three per install, ever.
        /// </summary>
        public static ReturnNoteResult? ReturnNote(string? stored, double now)
        {
            var tap = InstallTap(stored);
            if (tap == null || now < tap.Value.At) return null;
            double days = Math.Floor((now - tap.Value.At) / DayMs);
            int day = days <= 30 ? (int)days : -1;
            if (Array.IndexOf(ReturnDays, day) < 0 || tap.Value.Sent.Contains(day)) return null;
            var id = tap.Value.ClickId.ToLowerInvariant();
            return new ReturnNoteResult(day, id, "r" + day + "-" + id);
        }

        /// <summary>B33: storage value of the last push token sent (key <c>strait.pushToken</c>): <c>{"token":…,"at":…}</c>.</summary>
        public static string PushTokenValue(string token, double at) =>
            StraitJson.Serialize(new[] { new KeyValuePair<string, object?>("token", token), new KeyValuePair<string, object?>("at", at) });

        /// <summary>
        /// B33: whether <paramref name="token"/> should be sent at <paramref name="now"/>, and the token it replaces. Sent
        /// when it differs from the last one sent, or that send is 24 hours old or more (at most one request a day).
        /// </summary>
        public static (bool Send, string? PreviousToken) PushTokenDue(string? stored, string token, double now)
        {
            Dictionary<string, object?>? last = null;
            if (!string.IsNullOrEmpty(stored))
            {
                try { last = StraitJson.Parse(stored!) as Dictionary<string, object?>; }
                catch (Exception) { last = null; }
            }
            string? lastToken = last != null && last.TryGetValue("token", out var t) && t is string ts && ts.Length > 0 ? ts : null;
            double? at = last != null && last.TryGetValue("at", out var a) && a is double d && !double.IsNaN(d) && !double.IsInfinity(d) ? d : (double?)null;
            if (lastToken != token) return (true, lastToken);
            return (!at.HasValue || now < at.Value || now - at.Value >= DayMs, null);
        }

        /// <summary>B33: the install tap's id from <c>strait.installTap</c> (B28), or null.</summary>
        public static string? InstallTapClickId(string? stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            try
            {
                return StraitJson.Parse(stored!) is Dictionary<string, object?> tap && tap.TryGetValue("clickId", out var c) && c is string id && ClickIdRe.IsMatch(id)
                    ? id.ToLowerInvariant() : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>B33: the data key of the engine's daily silent push (uninstall tracking).</summary>
        public const string UninstallCheckKey = "strait_uninstall_check";

        /// <summary>B33: true for the daily uninstall-check silent message (its data): the game shows nothing for it.</summary>
        public static bool IsUninstallCheck(IDictionary<string, string>? data) => data != null && data.ContainsKey(UninstallCheckKey);

        /// <summary>The parsed install tap: a uuid tap id, a finite <c>at</c> &gt; 0, and the days sent (numbers only).</summary>
        internal static (string ClickId, double At, List<int> Sent)? InstallTap(string? stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            object? parsed;
            try { parsed = StraitJson.Parse(stored!); }
            catch (Exception) { return null; }
            if (!(parsed is Dictionary<string, object?> tap)) return null;
            if (!tap.TryGetValue("clickId", out var c) || !(c is string clickId) || !ClickIdRe.IsMatch(clickId)) return null;
            if (!tap.TryGetValue("at", out var a) || !(a is double at) || double.IsNaN(at) || double.IsInfinity(at) || at <= 0) return null;
            var sent = new List<int>();
            if (tap.TryGetValue("sent", out var s) && s is List<object?> list)
                foreach (var d in list) if (d is double n && n == Math.Floor(n) && Math.Abs(n) < int.MaxValue) sent.Add((int)n);
            return (clickId, at, sent);
        }

        /// <summary>Whether a failed report should be kept for retry: no answer (null), 429 or 5xx.</summary>
        /// <summary>
        /// True when the remembered tap (<paramref name="stored"/>, see <see cref="RememberTap"/>) is set but can no longer
        /// be used: unreadable, malformed, or opened more than <see cref="AttributionWindowMs"/> before <paramref name="now"/>
        /// (or after it). The SDK then deletes it instead of keeping it on the device (contract B18).
        /// </summary>
        public static bool StaleTap(string? stored, long now) =>
            !string.IsNullOrEmpty(stored) && EventClickId(stored, now) == null;

        private static readonly Regex HandoffUrlRe = new Regex(
            @"^([A-Za-z][A-Za-z0-9+.\-]*)://([^/?#\s]+)/h/([^/?#\s]*)/?(?:[?#]\S*)?\z", RegexOptions.CultureInvariant);
        private static readonly Regex HandoffTokenRe = new Regex(@"^[A-Za-z0-9_\-]{22}\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// The handoff token inside text read from the clipboard (contract B19), or null. Only a Strait handoff link
        /// counts: <c>https://&lt;link host&gt;/h/&lt;token&gt;</c>, where the host is one of this app's link hosts
        /// (<see cref="NormalizeLinkHosts"/>), the path is exactly <c>/h/</c> + 22 base64url characters (one trailing
        /// slash allowed) and the whole trimmed text is that one URL; a query or fragment after it is ignored. Scheme and
        /// host compare case-insensitively; the path and token are case-sensitive. Anything else gives null, and the SDK
        /// then sends nothing about the clipboard.
        /// </summary>
        public static string? ParseHandoffUrl(string? text, IEnumerable<string> linkHosts)
        {
            if (text == null) return null;
            var s = text.Trim();
            if (s.Length == 0 || s.Length > 2048) return null;
            var m = HandoffUrlRe.Match(s);
            if (!m.Success || m.Groups[1].Value.ToLowerInvariant() != "https") return null;
            var host = m.Groups[2].Value.ToLowerInvariant();
            bool known = false;
            if (linkHosts != null)
                foreach (var h in linkHosts)
                    if (h != null && h.ToLowerInvariant() == host) { known = true; break; }
            if (!known) return null;
            var token = m.Groups[3].Value;
            return HandoffTokenRe.IsMatch(token) ? token : null;
        }

        /// <summary>
        /// The URL an SDK reports to the engine (<c>/v1/open</c>, <c>/v1/resolve</c>) or saves in the open queue
        /// (contract B18): the query string and fragment are removed, except the first <c>utm_source</c> pair, kept byte
        /// for byte, because the engine reads it for channel attribution. Mirrors the engine's query reading: the query is
        /// what sits before any '#', between the first and second '?'.
        /// </summary>
        public static string ReportUrl(string? url)
        {
            if (url == null) return "";
            int hash = url.IndexOf('#');
            string noFragment = hash >= 0 ? url.Substring(0, hash) : url;
            int q = noFragment.IndexOf('?');
            if (q < 0) return noFragment;
            string baseUrl = noFragment.Substring(0, q);
            string query = noFragment.Substring(q + 1);
            int q2 = query.IndexOf('?');
            if (q2 >= 0) query = query.Substring(0, q2);
            foreach (var pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (string.Equals(eq >= 0 ? pair.Substring(0, eq) : pair, "utm_source", StringComparison.Ordinal))
                    return baseUrl + "?" + pair;
            }
            return baseUrl;
        }

        public static bool ShouldRetryReport(int? status) => status == null || status == 429 || status >= 500;

        /// <summary>
        /// The engine's IPv4-only match URL in an unmatched first-launch /v1/match reply (contract B24, engine
        /// ADR 0101), or null. Only an https URL whose path is exactly /v1/match (no query, fragment or credentials).
        /// </summary>
        public static string? Ipv4MatchUrl(object? value)
        {
            if (!(value is string s) || s.Length > 200 || !s.StartsWith("https://", StringComparison.Ordinal)) return null;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.Scheme != "https" || string.IsNullOrEmpty(u.Host)) return null;
            if (u.AbsolutePath != "/v1/match" || u.Query.Length > 0 || u.Fragment.Length > 0 || u.UserInfo.Length > 0) return null;
            return s;
        }

        /// <summary>C1 backoff: the first hold after a 429/5xx is 15-30 s; each one in a row doubles it, up to <see cref="RetryMaxMs"/>.</summary>
        public const long RetryBaseMs = 30_000;
        /// <summary>C1 backoff: never hold the queue longer than 1 hour (Retry-After included).</summary>
        public const long RetryMaxMs = 3_600_000;

        /// <summary>
        /// How long to hold the open/event queue after the <paramref name="failures"/>-th 429/5xx answer in a row
        /// (contract B14, C1). Exponential with equal jitter: step = min(RetryMaxMs, RetryBaseMs × 2^(failures−1)),
        /// wait floor(step/2 + random × step/2), so phones that failed together spread out. A Retry-After in whole
        /// seconds (1-9 ASCII digits, spaces trimmed; an HTTP date or anything else is ignored) is a floor. The
        /// result never exceeds RetryMaxMs. <paramref name="random"/> is in [0, 1].
        /// </summary>
        public static long RetryDelayMs(int failures, string? retryAfter, double random)
        {
            int n = Math.Min(Math.Max(failures, 1), 17);
            double half = Math.Min(RetryMaxMs, RetryBaseMs << (n - 1)) / 2.0;
            double r = double.IsNaN(random) ? 0 : Math.Min(Math.Max(random, 0), 1);
            long backoff = (long)Math.Floor(half + r * half);
            var t = retryAfter?.Trim();
            long server = t != null && Regex.IsMatch(t, @"\A[0-9]{1,9}\z")
                ? Math.Min(long.Parse(t, NumberStyles.None, CultureInfo.InvariantCulture), RetryMaxMs / 1000) * 1000
                : 0;
            return Math.Min(RetryMaxMs, Math.Max(backoff, server));
        }

        private const string OpenIdChars = "abcdefghijklmnopqrstuvwxyz0123456789";

        /// <summary>
        /// A unique id for one link open (the engine de-duplicates retries by it):
        /// <c>o_&lt;base36 ms&gt;_&lt;12 × [a-z0-9]&gt;</c>. <paramref name="random"/> returns [0, 1).
        /// </summary>
        public static string NewOpenId(long now, Func<double>? random = null)
        {
            random ??= DefaultRandom;
            var sb = new StringBuilder("o_").Append(ToBase36(now)).Append('_');
            for (int i = 0; i < 12; i++) sb.Append(OpenIdChars[(int)Math.Floor(random() * 36)]);
            return sb.ToString();
        }

        /// <summary>
        /// A unique id for one conversion event when the app gives none (contract B13a): the engine stores an
        /// eventId once, so a retried send is never counted twice. <c>e_&lt;base36 ms&gt;_&lt;12 × [a-z0-9]&gt;</c>.
        /// </summary>
        public static string NewEventId(long now, Func<double>? random = null) => "e" + NewOpenId(now, random).Substring(1);

        /// <summary>
        /// B6a: storage restored from a backup of another install (Android Auto Backup, a restored iPhone) brings back
        /// <c>strait.deferredChecked</c>. The app's install time, stored next to it, tells: a different stored time = a
        /// new install, so the check runs again. No stored time (an app updated from an older SDK) = adopt it, never a
        /// new install. Unknown install time (null, below 1 ms, not finite) = the B6 rule alone. Fractions are truncated.
        /// </summary>
        public static FirstLaunchStateResult FirstLaunchState(string? flag, string? storedInstallTime, double? installTime)
        {
            string? t = installTime is double d && !double.IsNaN(d) && !double.IsInfinity(d) && d >= 1 && d < 9e18
                ? ((long)Math.Truncate(d)).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : null;
            var stored = string.IsNullOrEmpty(storedInstallTime) ? null : storedInstallTime;
            if (flag != "1") return new FirstLaunchStateResult(true, false, t != null && t != stored ? t : null);
            if (t == null || t == stored) return new FirstLaunchStateResult(false, false, null);
            if (stored == null) return new FirstLaunchStateResult(false, false, t);
            return new FirstLaunchStateResult(true, true, t);
        }

        private static readonly Random Rng = new Random();
        internal static double DefaultRandom() { lock (Rng) return Rng.NextDouble(); }

        /// <summary>JS <c>n.toString(36)</c> for an integer.</summary>
        internal static string ToBase36(long n)
        {
            if (n == 0) return "0";
            var sb = new StringBuilder();
            ulong u = n < 0 ? (ulong)(-(n + 1)) + 1 : (ulong)n;
            while (u > 0) { sb.Insert(0, "0123456789abcdefghijklmnopqrstuvwxyz"[(int)(u % 36)]); u /= 36; }
            if (n < 0) sb.Insert(0, '-');
            return sb.ToString();
        }

        /// <summary>
        /// JS <c>decodeURIComponent(s.replace(/\+/g, ' '))</c>, returning the ORIGINAL string
        /// (pluses intact) when the escapes are malformed, exactly as the reference's catch does.
        /// </summary>
        internal static string Decode(string s)
        {
            var replaced = s.Replace('+', ' ');
            return TryDecodeUriComponent(replaced, out var decoded) ? decoded : s;
        }

        /// <summary>ECMAScript decodeURIComponent: strict UTF-8, any malformed escape fails.</summary>
        internal static bool TryDecodeUriComponent(string s, out string result)
        {
            result = s;
            if (s.IndexOf('%') < 0) return true;
            var sb = new StringBuilder(s.Length);
            int k = 0, len = s.Length;
            while (k < len)
            {
                char c = s[k];
                if (c != '%') { sb.Append(c); k++; continue; }
                if (!TryHexByte(s, k, out int b)) return false;
                k += 3;
                if ((b & 0x80) == 0) { sb.Append((char)b); continue; }
                int n;
                if ((b & 0xE0) == 0xC0) n = 2;
                else if ((b & 0xF0) == 0xE0) n = 3;
                else if ((b & 0xF8) == 0xF0) n = 4;
                else return false; // continuation byte or invalid lead
                int cp = b & (0xFF >> (n + 1));
                for (int j = 1; j < n; j++)
                {
                    if (k >= len || s[k] != '%' || !TryHexByte(s, k, out int cb)) return false;
                    if ((cb & 0xC0) != 0x80) return false;
                    cp = (cp << 6) | (cb & 0x3F);
                    k += 3;
                }
                int min = n == 2 ? 0x80 : n == 3 ? 0x800 : 0x10000;
                if (cp < min || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF)) return false;
                sb.Append(char.ConvertFromUtf32(cp));
            }
            result = sb.ToString();
            return true;
        }

        private static bool TryHexByte(string s, int pct, out int value)
        {
            value = 0;
            if (pct + 2 >= s.Length) return false; // need two chars after '%'
            int hi = HexVal(s[pct + 1]), lo = HexVal(s[pct + 2]);
            if (hi < 0 || lo < 0) return false;
            value = (hi << 4) | lo;
            return true;
        }

        private static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>String.prototype.trim: ECMAScript WhiteSpace + LineTerminator (not .NET's set).</summary>
        internal static string JsTrim(string s)
        {
            int start = 0, end = s.Length - 1;
            while (start <= end && IsJsSpace(s[start])) start++;
            while (end >= start && IsJsSpace(s[end])) end--;
            return s.Substring(start, end - start + 1);
        }

        private static bool IsJsSpace(char c)
        {
            switch (c)
            {
                case '\t': case '\n': case '\v': case '\f': case '\r': case ' ':
                case '\u00A0': case '\u1680': case '\u2028': case '\u2029':
                case '\u202F': case '\u205F': case '\u3000': case '\uFEFF':
                    return true;
                default:
                    return c >= '\u2000' && c <= '\u200A';
            }
        }
    }

    /// <summary>
    /// Tracks app lifecycle to label a link delivered while the app is running. Android wraps
    /// link delivery in a brief pause/resume and the link can arrive before or after the resume:
    /// a pause under <see cref="TransientPauseMs"/> is that delivery (app was on screen); a
    /// longer one means the user had left.
    /// </summary>
    public sealed class AppStateTracker
    {
        /// <summary>A link arriving this soon after the app came back to the front came "from background".</summary>
        public const int ResumeWindowMs = 2000;
        /// <summary>Pauses shorter than this are Android delivering the link, not the user leaving.</summary>
        public const int TransientPauseMs = 1000;

        private readonly object _gate = new object();
        private string _state = AppLifecycle.Active;
        private double _backgroundAt = double.NegativeInfinity;
        private double _resumeAt = double.NegativeInfinity;
        private double _backgroundFor;

        /// <param name="state">"active", "background" or "inactive".</param>
        /// <param name="now">Clock in ms.</param>
        public void OnState(string state, long now)
        {
            lock (_gate)
            {
                bool wasActive = _state == AppLifecycle.Active;
                bool isActive = state == AppLifecycle.Active;
                if (!isActive && wasActive) _backgroundAt = now;
                if (isActive && !wasActive)
                {
                    _resumeAt = now;
                    _backgroundFor = now - _backgroundAt;
                }
                _state = state;
            }
        }

        /// <summary>Label ("background" or "foreground") for a link delivered while running at <paramref name="now"/>.</summary>
        public string Classify(long now)
        {
            lock (_gate)
            {
                double? away = null;
                if (_state != AppLifecycle.Active) away = now - _backgroundAt;
                else if (now - _resumeAt <= ResumeWindowMs) away = _backgroundFor;
                return away.HasValue && away.Value >= TransientPauseMs ? LinkAppStates.Background : LinkAppStates.Foreground;
            }
        }
    }
}
