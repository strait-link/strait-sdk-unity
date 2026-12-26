# AGENTS.md: Strait Unity SDK (strait-sdk-unity)

Instructions for AI coding agents (Claude Code, Cursor, Codex, Copilot…) that add this SDK to an app or work on
this repo. Humans: see README.md.

C# library for Unity 2021.2+ (Api Compatibility Level .NET Standard 2.1). The game wires it to Unity: launch URL, deep-link events, storage, device fields.

## Install

Unity → Window → Package Manager → + → Add package from git URL:

```text
https://github.com/strait-link/strait-sdk-unity.git?path=src#v0.9.9
```

Keep `?path=src`. Android also needs `com.android.installreferrer:installreferrer:2.2` in Gradle (custom
`mainTemplate.gradle` or EDM4U). Link settings go in the exported Android / Xcode projects as for any app.

## Keys (the rule agents get wrong most)

- **Publishable key** `st_pub_live_…` (your developer page → Keys): goes in the app. It is the only key this SDK takes (`publishableKey`).
- **Secret key** `st_live_…` (developer page → Keys): server only. Never put it in an app: anyone can extract it and change your links.
- Never commit either key's real value to this repo, tests or examples. Use placeholders like `st_pub_live_…`.

## Receive links: the one pattern

```csharp
Client = new StraitClient(new StraitConfig {
    PublishableKey = "st_pub_live_…",          // never the secret key
    Endpoint = "https://hilltop.strait.link",         // the workspace's link domain
    Storage = new PlayerPrefsStore(),
    Platform = /* "android" | "ios" | "other" */,
    DeviceFields = StraitDevice.Collect,       // browser-equivalent values; not Screen.width
    InstallReferrer = Application.platform == RuntimePlatform.Android ? PlayReferrer.Get : null,
});
Client.OnLink += e => { if (e.Matched) Route(e.Path, e.Params); };    // past events replay
Application.deepLinkActivated += url => _ = Client.HandleUrl(url);     // while running
await Client.Start(Application.absoluteURL);                           // launch link + deferred check
```

Forward `OnApplicationPause` / `OnApplicationFocus` to `Client.OnAppState(...)`. On WebGL set
`Transport = new UnityWebRequestTransport()`.

Conversions: `await Client.TrackEvent("purchase", value: 4.99, currency: "USD", eventId: order.Id)` attaches the tap id
automatically. Your user: `Client.SetUserId(user.Id)` after sign-in, `Client.SetUserId(null)` on sign-out; later events
carry it to the `app.event` webhook (emails and phone numbers are hashed on the device, contract B27).

## Stop and ask the human

These steps need a person. Don't guess, invent values or work around them; stop and ask:

- **Signup and workspace**: creating the Strait account and workspace at https://app.straitlink.in (there is no API for it).
- **Keys**: the publishable key (`st_pub_live_…`) and, for server code only, the secret key. Ask the human to paste the publishable key; never ask for the secret key to go into the app.
- **Dashboard settings**: the app's Android package + SHA-256 fingerprints, iPhone Team ID + bundle id, the workspace handle (Dashboard → Settings). A workspace can also use its own custom link domain.
- **Store and signing**: the Play App Signing SHA-256 (Play Console → App integrity), Google Play / App Store uploads, Apple Team ID and entitlements in the exported Xcode project.
- **A real phone**: the final tap test below. Simulators and the editor can't prove that a verified link opens the app.

## Verify

Run these; don't assume. Loop until each one passes: fix what it reports, then run it again.

```sh
# 0. Keyless check of the link domain's App Links / Universal Links files (each finding has a fix)
curl "https://strait.link/v1/tools/app-links?domain=<handle>.strait.link"

# 0b. Dry-run a tap: what this link would do on a given phone, without recording a tap
curl "https://strait.link/v1/simulate?url=https://<handle>.strait.link/<slug>&ua=android&publishableKey=st_pub_live_…"
#    ua presets: android, iphone, ipad, desktop, instagram-ios, instagram-android, facebook-android, whatsapp-android, bot

# 1. The link domain serves the verification files with this app in them
curl https://<handle>.strait.link/.well-known/assetlinks.json              # Android: package + every SHA-256
curl https://<handle>.strait.link/.well-known/apple-app-site-association   # iPhone: TeamID.bundleId
#    (or the free checker: https://straitlink.in/tools/  ·  MCP tool: check_app_links)

# 2. Android verified the host (fresh install). Want: verified
adb shell pm get-app-links <package.name>
```

3. Tap a link from WhatsApp or Gmail on a real phone: the app opens on the right screen and `OnLink` fires
   with `e.Matched == true`. The tap and the open appear in Dashboard → Analytics.
4. Deferred (Android): install from a Google Play internal-testing build, tap the link before installing, open
   the app: `OnLink` fires with `e.Kind == "deferred"`, `e.Route == "install_referrer"`. iPhone links are live; iPhone install matching is live, off by default, and an Estimated match: the customer picks device matching and/or paste handoff in
   your developer page → Health (device matching is off by default for new workspaces).

If links open the browser: a missing SHA-256 (most often the Play App Signing key from Play Console → App
integrity), a typo in the host, or the app was installed before the files were right (reinstall). See
https://straitlink.in/docs/troubleshooting/.

## Working on this repo

- Test: `dotnet test test/Strait.Signature.Tests.csproj   # .NET 8, what CI runs` (must pass before any commit; check the exit code).
- The match signature and the pure helpers are pinned by shared golden vectors
  (`test/*vectors*.json`): byte-identical copies live in every SDK (the signature vectors also in the engine). Never edit a vector file
  here alone; vectors change only through `shared-spec/` and land in every repo together.
- The package's public identity (name, scope, owner, domain) lives only in `brand.json`; change it with
  `shared-spec/scripts/rename-brand.sh` (all SDKs) or `node scripts/brand.mjs --write`.
- Wire names are part of the contract: query params `strait_click` / `strait_link`, storage keys `strait.*`,
  headers `X-Strait-*`. Don't rename them.
- Brand: Strait (the company name is never spelt "Straight"). "Straight" and "Stamped" name the two halves of
  the product (the tap goes straight to the exact screen; every tap is recorded); the tagline is "Straight to the screen. On the record." Don't write superlatives ("best", "cheapest") or speed / match-rate numbers in
  docs or comments. iPhone links are live (proven on a real iPhone with the Swift reference app; this SDK's iOS glue is unit-tested and hasn't run on a real iPhone); iPhone install matching is live (proven on a real iPhone with the Swift reference app, 22 Dec 2026), off by default (the workspace owner switches it on), and an Estimated match. Never call it beta, experimental or opt-in; link https://straitlink.in/iphone-status/ instead of a match rate.

## More

- Docs for this SDK: https://straitlink.in/docs/sdks/unity/
- All docs: https://straitlink.in/docs/ · REST API: https://straitlink.in/docs/api/
- Strait from AI tools (MCP server: create links, check App Links files, trace taps): https://straitlink.in/ai/
