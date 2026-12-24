# ADR 0002: Native bridges in the package (`StraitUnity`)

Date: 14 Dec 2026 · Status: accepted (founder decision 14 Dec: build the parked competitor gaps now) · Ledger GAP-19
(`strait/ops/run-v13/proof/CHECKS/fi4-competitors.md` row 19: ChottuLink and Linkrunner ship full Unity SDKs).

## Problem
The ledger row says "Unity SDK receives links and deferred links, not only the signature". The "signature only"
claim is stale: since 0.8 the C# `StraitClient` handles direct links, short-link resolve, the deferred check (Play
referrer, device match, paste handoff), open reports, events, consent and doctor, tested against the shared vectors
(297 tests). What a game still could not do was **receive** links on a device without copying native code from the
README: the Play Install Referrer reader (Java interop + a Gradle dependency), the device fields (Android metrics,
an iOS `.mm` file), the install time, PlayerPrefs storage and the lifecycle hooks. Rivals install with one package
and one init call. A game that skipped any README block silently lost deferred links (no device fields = `/v1/match`
answers 400; no referrer = no exact Android match).

## Who it serves
The Unity developer: two calls (`StraitUnity.Config`, `StraitUnity.Connect`) instead of five README blocks, so
direct and deferred links work the first time. The marketing team: Android installs matched exactly (Play
referrer), not by fingerprint.

## Options
1. **Do nothing.** Keep the README blocks. The gap stays: setup is error-prone and rivals look complete.
2. **Bridge to the native Strait SDKs** (call `sdk-android` and `sdk-swift` from C# through JNI / Objective-C and drop
   the C# client on phones). Rejected:
   - two link engines per platform, and the one the game runs would no longer be the one CI checks against the
     shared vectors (Unity's C# client is);
   - `sdk-swift` is a Swift Package; Unity's iOS export is an Xcode project without Swift Package wiring, so every
     game would need a post-build script to add it; `sdk-android` is not on Maven Central yet (founder item);
   - every event, callback and setting crosses a native boundary on both platforms (more code than the bridges);
   - WebGL and desktop would still need the C# client.
3. **Chosen: ship the platform bridges in the package**, next to the unchanged C# client. A second assembly
   `Strait.Sdk.Unity` (references `Strait.Sdk`, uses UnityEngine) holds exactly the code the README asked games to
   copy, now maintained and compiled in CI:
   - `StraitUnity.Config(key, endpoint)`: a `StraitConfig` with `StraitPlayerPrefsStore`, the platform, device fields
     (Android `DisplayMetrics` / `Locale` / `TimeZone`; iOS `Plugins/iOS/StraitDevice.mm`), device class, install time
     and `PlayInstallReferrer` (Android).
   - `StraitUnity.Connect(client)`: `Application.deepLinkActivated` → `HandleUrl`, a hidden `StraitLifecycle`
     MonoBehaviour (pause / focus → `OnAppState`, destroy → `Stop`), then `Start(Application.absoluteURL)`.
   - `Editor/StraitDependencies.xml`: EDM4U adds `com.android.installreferrer:installreferrer:2.2` (the reused,
     standard way Unity packages declare Android libraries; `mainTemplate.gradle` documented as the fallback).
   "Bridge to native" therefore means bridging to the platform APIs Unity lacks, not to a second Strait engine.

## Security lens
No new data or endpoint: the same fields the README code collected, sent by the same client under the same rules
(B18, opt-out, consent). The iOS symbols are prefixed (`StraitDevice_*`) so an old sample copy cannot collide. The
referrer reader fails closed (null after 5 s, no library, or any Java exception), which the SDK already handles.

## Architecture lens
The core assembly keeps `noEngineReferences: true`, so `dotnet test` still covers every behaviour. The bridges are
compiled in CI three times against Unity API stubs (editor, `UNITY_ANDROID`, `UNITY_IOS`), and
`test/UnityBridgeLayoutTests.cs` guards the joins CI cannot run: the package lists the new folders, the bridge
assembly references the core one, every iOS `DllImport` has its C symbol in the `.mm` (a miss is a link error only
in the game's Xcode build), and EDM4U adds the library the Android bridge calls. Not yet proven in the Unity editor
or on a device (no Unity licence on this machine): that run is the remaining proof step.

## Cost
No runtime cost beyond the README code it replaces. Upgrade: games that copied the README code keep working (the
names differ: `StraitUnity` / `StraitPlayerPrefsStore` vs the sample's global `StraitDevice` / `PlayerPrefsStore`).

## Re-check, 23 Dec 2026 (lane W2-7): wrap the native SDKs instead?
The W2-7 brief asked again to wrap `sdk-android` 0.10.9 (AAR + `AndroidJavaProxy`) and `StraitSDK` 0.11.10
(Objective-C/Swift bridge + `DllImport`). Checked against the current code; option 3 stays:
- `sdk-android` is a pure-JVM library: Intents, lifecycle, Install Referrer, storage and display metrics are all
  injected through its `StraitConfig` (its README, "pure JVM"). A Unity wrap would still need every bridge in
  `StraitUnity.cs`, plus a proxy for each event and call. It ships on JitPack only (no Maven Central yet), so EDM4U
  would also need a custom repository line in every game.
- `StraitSDK` is Swift Package only (no CocoaPods pod; `trunk.cocoapods.org` has none). Unity's Xcode export and
  EDM4U take pods, not Swift packages, so every game would need a post-build step that edits the Xcode project.
- The C# client already passes the same shared vectors as both native SDKs (conformance v19, 375 cases); wrapping
  would add a second engine per platform without adding a behaviour.
Revisit if a native SDK gains something the C# client cannot do in C# (for example a store sheet or App Clip), and
then wrap only that call.

## Native proof without a Unity editor (23 Dec 2026)
`scripts/native-check.sh` (CI job `native`, macos-latest) proves what can be proven without Unity:
- iOS: both plugins compile for iPhone and the simulator with ARC on and off at `-Werror`; every C# `DllImport` has
  its symbol; `test/native/ios/Harness.mm` runs on an iPhone simulator and calls each function (iPhone 17 Pro:
  402 pt, scale 3, `en-IN`, `Asia/Kolkata`; detect calls back on the main queue; strings freed with `free()`).
- Android: `test/native/android/JniCheck.java` checks, by reflection, every class, method and field the bridge
  reaches through `AndroidJavaClass` / `AndroidJavaObject` / `AndroidJavaProxy`, with the exact JNI types, against
  `android.jar` (API 34) and Google's Install Referrer 2.2 (hash-pinned): 45 checks. A layout test fails if a string
  in the bridge's Android blocks is missing from it.
Still unproven: a Unity editor import (asmdef, `.meta`, EDM4U resolve), an IL2CPP player build, Unity's
`UnityPlayer.currentActivity`, and a real tap on an Android phone and an iPhone.
