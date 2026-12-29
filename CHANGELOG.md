# Changelog

## Unreleased (0.10.0)

- **The native bridges ship in the package** (ledger GAP-19, ADR 0002): a new `Strait.Sdk.Unity` assembly with
  `StraitUnity.Config(key, endpoint)` (PlayerPrefs storage, device fields, phone or tablet, install time and, on Android,
  the Play Install Referrer, all wired) and `StraitUnity.Connect(client)` (links while the game runs, lifecycle through a
  hidden `StraitLifecycle` object, then the launch link and the deferred check). iOS device fields come from
  `Plugins/iOS/StraitDevice.mm` (symbols `StraitDevice_*`, so an old sample copy doesn't collide). Android's Play
  referrer library is added by EDM4U from `Editor/StraitDependencies.xml` (or one `mainTemplate.gradle` line). Direct and
  deferred links now work with two calls instead of README code. The Quick start sample uses them (its
  `StraitDevice.cs` / `.mm` are gone). The C# client is unchanged and stays the one link engine. CI compiles the bridges
  for the editor, Android and iOS against Unity API stubs, and `scripts/native-check.sh` (CI job `native`) compiles the iOS
  plugins for iPhone and the simulator, runs them on an iPhone simulator, and checks every Android class, method and
  field the bridge calls by name against `android.jar` and Install Referrer 2.2. Not yet run in the Unity editor or on
  a phone.

## 0.9.9 (22 Dec 2026)

- `StraitClient.ScreenShown(name)` (contract B29, shared-spec ADR 0013): call it on the screen your router opened
  for a link, within 30 s of the open. The SDK sends one note per link open (`POST /v1/open {kind: "screen",
  screen, openId}` of the last direct or matched deferred open, kept in memory only), saved and retried like an
  open report. Names: 1 to 64 of letters, digits and `_ . : / -`; anything else sends nothing. Nothing while
  switched off or waiting for consent (`WaitForConsent`). Engines without it answer 400, which ends the note. The
  note never goes ahead of its open: it waits while the open is being sent, and queues behind it when the open is
  still queued offline (R1, shared-spec e14092e, b9ba8a2).
- Conformance vectors v19 (`screenNote`, `SCREEN_WINDOW_MS`). The J15 update gate (`pendingUpdateLinkDue`,
  `UPDATE_LINK_TTL_MS`) is not in the Unity SDK and is exempt in spec-pin.json.

## 0.9.8 (22 Dec 2026)

- Docs: iPhone install matching is live (proven on a real iPhone 13, iOS 26.1, 22 Dec 2026) and stays off by
  default until the workspace owner switches it on. The README and AGENTS.md no longer call it opt-in or say the
  real-iPhone run is pending. No code change.
- Uninstall tracking (contract B33, shared-spec ADR 0017, engine ADR 0271; off until the workspace turns it on):
  `SetPushToken(token)` sends the game's FCM / APNs token to `POST /v1/push-token` with the install tap, at most once a
  day or when it changes, never while switched off; `SetEnabled(false)` asks the engine to forget it (`forget: true`).
  `StraitCore.IsUninstallCheck(data)` / `UninstallCheckKey` mark the daily silent push.
- `HandlePushOpen(url, launched)` (contract B32, shared-spec ADR 0016, engine ADR 0270): call it from your push
  plugin's "notification opened" callback with the push's link. It routes like any link and reports the open with
  route `push` (`/v1/resolve` for a short link, else `/v1/open`; queued and retried like every open), joined to the
  link's tap. `LinkRoutes.Push` is new. Needs an engine with migration 0270 (an older engine records it as `app_link`).
- `WaitForConsent` (contract B31, shared-spec ADR 0015): `new StraitConfig { …, WaitForConsent = true }` starts the SDK
  switched off until the game calls `SetEnabled(true)` after the player agreed (DPDP / GDPR consent first). Until then
  no open reports, events, install matching or clipboard reads; links still route (short links through `/v1/lookup`,
  which records nothing) and the first-launch install check waits for the answer. The answer is kept in `Storage`;
  unreadable storage reads as no answer (off). Default `false`: nothing changes for games that don't set it.
- "Came back" notes (contract B28, shared-spec ADR 0012): the SDK keeps the tap id of the link that brought the
  install (`strait.installTap`, written once by the install's first open) and sends at most three notes per install,
  ever: on day 1, 7 and 30 after the install, the first time the game starts or comes to the front that day
  (`POST /v1/open {kind: "return", day, clickId, openId: "r<day>-<tap id>"}`, saved and retried like an open report).
  No new identifier. Nothing while switched off; `SetEnabled(false)` also deletes the install tap.
  Feeds the dashboard's Came back D1 / D7 / D30 columns. Conformance vectors v17 (`returnNote`).
  A WebGL build sends none (a web page has no install; B28 says never on the web): set by `UNITY_WEBGL`.
- `doctor()` fixes point where a developer can act, in the V13 dashboard's words (shared-spec ADR 0002 amendment,
  10 Dec 2026): app IDs and fingerprints → "step 2 of your developer page or Settings › Your app and website"; the
  publishable key and link domain → "step 1 of your developer page"; a secret key in the app → revoke it in "Developer ›
  Keys (sign in to Strait)". No retired screen names (Get started, Apps & stores, Secret keys). Same wording in every
  Strait SDK and the CLI; doctor vectors regenerated (byte-identical copies).

## 0.9.7 (10 Nov 2026)

- `setUserId` lower-cases an email the same way in every Strait SDK and the engine (contract B27 v16, shared-spec
  ADR 0011): letter by letter, with no language rules, `İ` → `i̇` (i + U+0307) and `Σ` → `σ` (never the word-final `ς`).
  Emails with `İ` now hash like every other SDK (`ToLowerInvariant` left `İ` as it was). ASCII emails keep their hash. Conformance vectors v16.

## 0.9.6 (10 Nov 2026)

- `setUserId` hashes more ways of writing a phone number, so none leaves the phone raw (contract B27 v15, shared-spec
  ADR 0010): `(+91) 98765 43210`, `00 91 …`, numbers copied from the contacts app (no-break spaces, invisible
  direction marks), Unicode dashes and the minus sign, `/`, `tel:` links, full-width digits and Indian / Arabic
  digits. An id with `＠` is hashed like one with `@`. **The hashed form of a phone now keeps its `+`:**
  `+91 98765 43210` and `0091 98765 43210` are sent as `sha256("+919876543210")` (E.164, as most apps store it);
  `98765 43210` stays `sha256("9876543210")`. Conformance vectors v15.

## 0.9.5 (10 Nov 2026)

- `SetUserId(id)` (contract B27, shared-spec ADR 0009): call it after your sign-in and `SetUserId(null)` on sign-out.
  Later `TrackEvent` calls carry the id to your `app.event` webhook (`userId`, `userIdHashed`), so you can join Strait
  events to your own players and see which campaigns bring paying ones. Emails and phone numbers are hashed on the phone
  (SHA-256, `System.Security.Cryptography`, no new dependency) and never leave it raw. Memory only, never logged,
  cleared and not sent while switched off. The id is taken when you call `TrackEvent`, so a sign-out right after
  doesn't change it; an event saved offline keeps it on the device until it is sent (up to 7 days, deleted on opt-out).
  New `StraitCore.UserIdField` and `StraitCore.UserIdMax = 128`. Conformance vectors v14 (`userId` group).

## 0.9.4 (9 Nov 2026)

- The install now keeps its campaign. On Android's first launch the SDK sends the Google Play install referrer your
  `StraitConfig.InstallReferrer` returns (`installReferrer`, contract B26, shared-spec ADR 0008) with the call that
  records the install (`/v1/referrer` and its `/v1/match` fallback), so Strait can show which campaign brought it
  (`utm_source`, `utm_medium`, `utm_campaign`, `utm_term`, `utm_content`) even when the ad never went through a Strait
  link. Strait keeps only those five tags; `gclid` and everything else is dropped on arrival and the raw string is never
  stored. Not sent on `CheckDeferred()`, on iPhone, when longer than 4096 characters, or while switched off
  (`SetEnabled(false)` sends nothing at all, as before).

## 0.9.3 (9 Nov 2026)

- New: every call that records an app open or install (`/v1/resolve`, `/v1/open`, `/v1/referrer`, `/v1/match`,
  `/v1/handoff/claim`) now names this SDK, `sdkVersion = "unity/0.9.3"` (contract B25, shared-spec ADR 0007). Unity sent
  no version before, so Strait couldn't tell which SDK version a game runs; now the dashboard can say when your game is on
  an older Unity SDK. Opens saved offline keep the version they were made with. `/v1/event` and the opted-out
  `/v1/lookup` send none. New public constant `StraitClient.SdkVersion` (the plain number).

## 0.9.2 (9 Nov 2026)

- iPhone install matching across IPv4 / IPv6 (contract B24, engine ADR 0101): when Safari tapped the link over IPv4
  and the game's first launch asks over IPv6, the engine's answer names its IPv4-only URL and the SDK asks once more
  there, with the same request (same openId, same fields, nothing new collected). A match there is `probable`
  (never `exact`). Nothing is sent while Strait is switched off, and the read-only `CheckDeferred()` never asks twice.

## 0.9.1 (8 Nov 2026)

- `doctor()` (contract B23, shared-spec ADR 0002 amendment of 7 Nov): on a Strait link domain before Dashboard → Apps & stores is filled in (it answers 404 `{"error":"not configured"}`, the usual first-time state) the finding is now `app.none` with "Fill in Dashboard → Apps & stores (package name and SHA-256 fingerprint / Team ID and bundle ID), wait a minute, then check again", not `host.file_missing` ("use your Strait link domain as endpoint", which you already were). Every `app.none` fix now names those fields. 51 shared doctor vectors (was 43).
- README: starts with a guided setup section (no `strait init` for this platform yet: the Quick start sample, or the Strait MCP `get_started` prompt), before the manual quick start.
- README: the iPhone badge says "iPhone links: live · install matching: opt-in", the same words as the website and platform status (was "iPhone: live").

## 0.9.0 (7 Nov 2026)

- New opt-out switch for consent flows (India's DPDP Act, GDPR): `await Client.SetEnabled(false)` until the
  person agrees, `SetEnabled(true)` after, `IsEnabled()` reads it. While off the SDK sends no open reports or
  events, does no install or clipboard matching (`CheckDeferred`/`ClaimHandoff` return `reason "disabled"`),
  remembers no tap and deletes the reports and tap saved on the device. Kept across launches in your `Storage`
  (`strait.enabled`); default on, so nothing changes for existing games. Links that carry their own
  destination still reach `OnLink`; a Strait short link is looked up through `POST /v1/lookup`, which records
  nothing (key + host + path only), so it still routes (`reason "disabled"` only if that lookup fails). A first
  launch while off keeps its deferred check due: `SetEnabled(true)` runs it. Switched off during that check, the
  iPhone clipboard (paste handoff) is not read, so no paste prompt. Same contract as the React Native,
  Android, Swift, Flutter and web SDKs (ADR `docs/adr/0001-opt-out.md`).
- Fix: reinstalls from a link are no longer lost. Android Auto Backup and restored iPhones put back
  PlayerPrefs, and with it the "deferred check done" flag, so a reinstall skipped its deferred link and
  was never counted. New optional `StraitConfig.InstallTime` (`Func<long?>`, Unix ms): the SDK stores it
  as `strait.installTime` and runs the check again when it changed; an update, or a game updated from an
  older SDK, is never a new install (contract B6a, shared-spec ADR 0003). The Quick start sample's
  `StraitDevice.InstallTime` reads `PackageInfo.firstInstallTime` on Android and a backup-excluded
  marker file on iOS. New `StraitCore.FirstLaunchState`.
- New: `TrackEvent(..., eventId: order.Id)`; the engine stores each eventId once. Left out, the SDK makes
  one (`StraitCore.NewEventId`), so a retry never counts twice. Events that can't be sent (offline, 429,
  5xx) are kept in the open-report queue and sent later; `PendingOpenReports()` counts them (contract
  B13a, ADR 0004).
- Fix: when the server is busy (429 or 5xx) the saved queue no longer sends its whole backlog on
  every foreground. A flush stops at the first 429/5xx and the queue waits 15–30 s, doubling each
  time in a row up to 1 hour, and at least the server's `Retry-After` (contract B14 backoff, C1,
  shared-spec ADR 0005). New opens and events are still sent once when they happen. New
  `StraitCore.RetryDelayMs`; the default transport passes `Retry-After`, and a custom one can too by
  implementing `IStraitRetryAfterTransport` (the README's WebGL `UnityWebRequestTransport` does).
- Conformance vectors v11 (`firstLaunchState`, `retryDelay`).

## 0.8.7

- New `StraitClient.Doctor(appId, certSha256, log)`: a setup check for debug builds (contract B23,
  shared-spec ADR 0002). One GET of the link host's `assetlinks.json` (Android) or
  `apple-app-site-association` (iOS), then the pure `Doctor.Findings`: key, endpoint, whether the host
  lists this game (`Application.identifier`) and, on Android, its signing certificate. Same finding ids
  and wording as every Strait SDK; never throws; logs each finding (`log: Debug.Log`). The example app
  calls it in debug builds.

## 0.8.6

- New `StraitConfig.DeviceClass` (contract B14, engine ADR 0039): `"phone"` or `"tablet"` is sent with
  `/v1/resolve` and `/v1/open` (queued retries too). New `StraitCore.DeviceClassForSize` (>= 600 dp =
  tablet) and `StraitCore.DeviceClassForModel` (`SystemInfo.deviceModel` "iPad…" = tablet); the Quick
  start sample's `StraitDevice.Class` wires both. Left out when not supplied; older engines ignore it.
  Conformance vectors v9.
- Docs: iPhone links are live and iPhone install matching is opt-in (off until you choose it) in
  the README (no "beta" for iPhone). No behaviour change.

## 0.8.5

- Fix: a link that opens the game while the first-launch deferred check is still running is no
  longer followed by that check's *match* either (0.8.4 held back only its "no link" event). The
  game stays on the screen the player just tapped instead of jumping to a stale pre-install
  destination. The engine still counts the install and records and attributes the match as before,
  the check is still marked done, and the match is not replayed to late `OnLink` subscribers.
  `CheckDeferred()` still returns (and raises) its answer (contract B6).
- iPhone paste handoff: once a link has opened the game in this launch, the first-launch check no
  longer reads the clipboard, so iOS shows no "Allow Paste" prompt for an answer that won't be
  delivered. Checked again right after the prompt-free URL detect; a clipboard already read is
  claimed as before (contract B6/B19).
- Known gap (no API change): if the check had already raised `OnLinkStart` when the link arrived,
  no `OnLink` event with that start's `Id` follows. The documented pattern (loading on at any
  `OnLinkStart`, off at any `OnLink`) stays correct because the link's own start and event come
  after it; a game that tracks loading per `Id` should also clear pending deferred ids when a
  `direct` event arrives.

## 0.8.4

- Fix: a link that opens the game while the first-launch deferred check is still running is no
  longer followed by that check's "no link" event (`Matched = false`, `no_match` or `network`).
  Found with the React Native SDK on an Android emulator (13 Oct): the link was delivered and the
  check's `false` came right after it, so a game that routes home on `!Matched` left the right
  screen. Unity had the same race (the quick-start sample wires `deepLinkActivated` before
  `Start`). The check still runs and counts the install, and is marked done (or retried next
  launch) as before; only its no-link event is not delivered, and it raises no
  `OnLinkStart` once a link is here (a loading state would never end). A deferred match is still
  delivered; `CheckDeferred()` is unchanged (contract B6).

## 0.8.3

- Quick start sample (SDK-24): `StraitBootstrap` now passes `DeviceFields = StraitDevice.Collect`, and the
  sample ships the README's `StraitDevice.cs` (Android via `AndroidJavaClass`, iOS via `StraitDevice.mm`).
  Before, it sent no device fields, so `/v1/match` answered 400 and a game built from the sample never
  got its deferred link. Editor / desktop still send none. No SDK code change.

## 0.8.2

- `checkDeferred()` (the debug / settings re-check) now sends `"record": false` on `/v1/match` and `/v1/referrer`, so the
  engine answers the match without adding an install, an open or an `install.matched` webhook
  (contract B6: it never adds an install). The once-per-install check is unchanged. Takes effect
  once the engine with `record` support is live; an older engine ignores the field.

## 0.8.1

- README: the common Strait SDK header (logo, the promise "Straight to the screen. On the record.",
  badges, links to docs, platform status and the changelog), a platform features table in the
  availability words (Live / Beta / Planned / Not yet) with the iPhone beta truth (the method is
  the customer's choice, device matching off by default), and a "Docs and support" section
  (Talk to the Strait team). The same structure in all seven SDK READMEs (design system v5).
- iPhone deferred method is the customer's choice, applied at runtime (founder decision
  10 Oct 2026). Dashboard Settings → iPhone installs has two switches, device matching and
  paste handoff; off/off, device only, paste only and both all work. The SDK now reads the
  choice live from the engine's `/v1/match` reply (`ios: {deviceMatching, pasteHandoff}`)
  on the once-per-install check and never stores it, so a change needs no game update. The
  clipboard is read only when that reply found no match and says `pasteHandoff: true`; a
  failed `/v1/match` no longer reads the clipboard (reason `network`, retried next launch);
  an older engine without the field means off. Device matching is off by default for new
  workspaces (engine migration 0061). `StraitConfig.ClipboardBoost` is `[Obsolete]` and
  ignored.
- Clipboard boost order (B19): the first-launch iPhone check now runs device matching
  (`/v1/match`) first and reads the clipboard / claims the handoff only when it returns no
  match or fails. A device match no longer shows iOS's "Allow Paste" prompt. Same `openId`
  across both attempts; one event. `claimHandoff` is unchanged.
- Old Firebase Dynamic Links (shared-spec/SDK-CONTRACT.md B22, conformance vectors v8). Add your
  `<x>.page.link` host to `LinkHosts` (and keep `applinks:<x>.page.link` / the page.link intent filter in
  your build): a page.link **short** link is looked up through `/v1/resolve` like any short link (the
  engine matches the old host + code of links you imported), and a page.link **long** link
  (`https://<x>.page.link/?link=<url>&…`) opens its `link=` destination straight away, on the device, with no
  lookup. Only `*.page.link` hosts at the root path, only an http(s) `link`. New core function
  `StraitCore.PageLinkLongLink`. Not yet tested on a real iPhone.

## 0.8.0

- iPhone clipboard boost, opt-in (shared-spec/SDK-CONTRACT.md B19). New `StraitConfig.ClipboardBoost`
  (default **false**: the SDK never touches the clipboard) and `StraitConfig.Clipboard`
  (`IStraitClipboard`). With it on, the once-per-install deferred check on iOS asks, without a prompt,
  whether the clipboard probably holds a web URL (`UIPasteboard detectPatterns`), reads it only then
  (iOS shows its "Allow Paste" prompt), and claims a Strait handoff link with
  `POST /v1/handoff/claim` for an exact match (`LinkEvent.Route` `"clipboard"`); otherwise the
  normal `/v1/match` runs with the same open id. `CheckDeferred()` never reads the clipboard.
- New `StraitClient.ClaimHandoff(text)` for a paste button (no prompt), new core function
  `StraitCore.ParseHandoffUrl` (conformance vectors v7), new route `LinkRoutes.Clipboard`.
- New `IosStraitClipboard` + native `Plugins/iOS/StraitClipboard.mm` (iOS player builds only; not
  compiled in CI, not yet tried on a device).

## 0.7.2

- Privacy hardening (shared-spec/SDK-CONTRACT.md B18): the URL sent with an open report
  (`/v1/open`, `/v1/resolve`) and saved in the offline queue (`strait.pendingOpens`) keeps only
  scheme, host, path and the first `utm_source` pair (the engine reads that for channel
  attribution and nothing else). Query and fragment never leave the device or reach storage;
  reports queued by an older version are stripped when the queue is next read. Your `OnLink`
  events still carry the full URL. New core functions `StraitCore.ReportUrl` and
  `StraitCore.StaleTap` (conformance vectors v6).
- An expired remembered tap id (`strait.lastTap`, older than 7 days) is now deleted at `Start`
  and when `TrackEvent` reads it, instead of only being ignored.
- `new StraitClient(...)` throws `ArgumentException` ("StraitClient: publishableKey is required" /
  "StraitClient: endpoint is required") when the publishable key or endpoint is empty or blank,
  instead of failing later on every request.

## 0.7.1

- Report the portrait screen width so a first launch in landscape still matches the tap
  (shared-spec/SDK-CONTRACT.md B17): new core function `StraitCore.PortraitScreenWidth(w, h)`
  (the shorter side, rounded like the browser; conformance vectors v5). The README's device
  snippet uses it.

## 0.7.0

- Every attributed open now supplies the tap id (shared-spec/SDK-CONTRACT.md B16): when
  `/v1/resolve` (verified short link), `/v1/match` (fingerprint) or `/v1/referrer` (Play
  install) returns `clickId`, it is remembered as `strait.lastTap` and sent with conversion
  events. A reply without one (older engine) keeps the 0.6.0 behaviour.
- New core function: `StraitCore.ReplyClickId` (conformance vectors v4).

## 0.6.0

- Conversion events carry the tap id (shared-spec/SDK-CONTRACT.md B15): the tap id of the last
  attributed link open (browser hand-off `strait_click`, or the Play referrer on a deferred
  install) is remembered under `strait.lastTap` and sent as `clickId` with `TrackEvent` for 7
  days. A newer short-link or fingerprint open forgets it. `TrackEvent(name, clickId: …)`
  overrides it.
- New core API: `StraitCore.EventClickId`, `StraitCore.RememberTap`,
  `StraitCore.AttributionWindowMs`, `StraitClient.TapKey` (conformance vectors v3).

## 0.5.0

Renamed to Strait (breaking, clean break: no aliases for the names from before the rename are kept).

- New names: package `com.strait.sdk`; namespace `Strait`; assembly
  `Strait.Sdk` (`Strait.Sdk.asmdef`; `.meta` GUIDs unchanged, so GUID references
  keep resolving; asmdef references by name must change to `Strait.Sdk`); test project `Strait.Signature.csproj`.
- Types (new names): `StraitClient`, `StraitConfig`, `StraitCore`, `StraitJson`, `StraitSignature`,
  `IStraitTransport`; `ParseStraitLink` / `ParseStraitClick`. Sample `StraitBootstrap`.
- Wire params are now `strait_click` and `strait_link`; the params from before the rename are no longer read.
- Storage keys are now `strait.*` (`strait.deferredChecked`, `strait.pendingOpens`); values saved
  under the old keys are ignored, so a deferred link may be checked once more after upgrading.
- Publishable keys are issued as `st_pub_live_…` / `st_pub_test_…`.

## 0.4.0

Reports every link open exactly once (`shared-spec/SDK-CONTRACT.md` B14, plus the B4/B6/B7/B8 revisions).

- `StraitCore`: `ParseStraitClick`, `TakeClickId`, `PruneOpenQueue`, `ShouldRetryReport`, `NewOpenId`,
  `OpenQueueMax` / `OpenQueueMaxAgeMs`. `ClassifyUrl` strips the `strait_click` tap id and returns it as `ClickId`.
- `StraitClient`: each open's id (`o_<base36 ms>_<12 chars>`) is the `LinkEvent.Id`. Short links send
  `openId, appState, firstLaunch, at` with `/v1/resolve` (falls back to `/v1/open` unless `recorded:true`);
  other URLs are reported via `/v1/open` without delaying `OnLink`. Unsent reports are saved under
  `strait.pendingOpens` and retried on `Start`, on `OnAppState("active")` and after any successful report.
  New `PendingOpenReports()` and `FlushOpenReports()`.
- Deferred: `/v1/referrer` sends the tap id; `/v1/referrer` and `/v1/match` carry `openId` + `at`. The
  once-per-install flag is set only once the engine answered (no answer / 429 / 5xx → retried next
  launch). `CheckDeferred()` sends no `openId`.
- `conformance-vectors.json` v2; tests port `sdk-react-native/test/opens.test.ts`. Unreadable storage counts as "deferred already checked". 97 tests.

### Packaging

- Installable with Unity Package Manager from the git URL (`?path=src`) and ready for
  OpenUPM: `src/package.json` (`unity` 2021.2, samples), a `Strait.Sdk` assembly
  definition (no engine references), `csc.rsp` (nullable annotations on), stable
  `.meta` files for every package file (`scripts/unity-meta.mjs`), and a
  **Quick start** sample (`Samples~/QuickStart`, not compiled by `dotnet test`).
- Package name (`com.<brand>.sdk`), display name, URLs and copyright holder come from
  `brand.json` (applied by `scripts/brand.mjs`). MIT `LICENSE` added.
- Tag `vX.Y.Z` → GitHub Actions runs the tests and checks the package; OpenUPM
  picks the tag up by itself. See PUBLISHING.md.

## 0.3.0

Brings the SDK to parity with the React Native reference (`shared-spec/SDK-CONTRACT.md`, B1–B13).

- `StraitCore`: 1:1 ports of `browserScreenWidth`, `splitUrl` (no `System.Uri`; JS
  `decodeURIComponent` and `trim` semantics), `parseStraitLink`, `classifyUrl` and
  `normalizeLinkHosts`. Also `AppStateTracker` (2000 / 1000 ms).
- `StraitClient`: launch and running links, short-link resolve (`/v1/resolve`), and a
  deferred check once per install (Android referrer → `/v1/referrer`, else `/v1/match`).
  Adds `OnLink` with replay, `OnLinkStart`, `TrackEvent`, `ReportFingerprint`,
  `CompareFingerprint` and `Stop`. It never throws; network failure gives `reason: "network"`.
- Pluggable `IKeyValueStore`, `IStraitTransport` (default `HttpClientTransport`), device
  fields, install referrer and clock. There is no UnityEngine dependency.
- `StraitJson`: a dependency-free escaping writer and strict parser (B11). Unity needs no
  extra DLLs.
- Tests: every `conformance-vectors.json` case, the RN client scenarios ported with a fake
  transport and clock, and JSON tests.
- README: how to wire `Application.deepLinkActivated` / `absoluteURL`,
  `OnApplicationPause` / `OnApplicationFocus`, PlayerPrefs, device fields, the Play
  referrer and a WebGL transport.

## 0.1.0

- C# port of the deferred-match signature, with golden-vector parity (dotnet CI).
