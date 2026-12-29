#!/usr/bin/env bash
# GAP-19 native proof without a Unity editor: checks the code Unity hands to Xcode and to Android.
#   iOS (macOS + Xcode): compiles src/Plugins/iOS/*.mm for iPhone and the simulator (ARC on and off, -Werror),
#     checks every C# DllImport("__Internal") has its symbol, then runs test/native/ios/Harness.mm on an iPhone
#     simulator (calls each function). Uses STRAIT_SIM (a simulator UDID) if set, else boots the first available
#     iPhone and shuts it down again.
#   Android (JDK 11+, an Android SDK platform): checks every class, method and field StraitUnity.cs reaches through
#     AndroidJavaClass / AndroidJavaObject / AndroidJavaProxy against android.jar and Google's Install Referrer 2.2
#     (test/native/android/JniCheck.java).
# Usage: scripts/native-check.sh [ios|android|all]   (default all). Not proven here: a Unity editor import, an
# IL2CPP player build, and a real phone.
set -euo pipefail
cd "$(dirname "$0")/.."
what="${1:-all}"
out="$(mktemp -d "${TMPDIR:-/tmp}/strait-native.XXXXXX")"
echo "native-check: work dir $out"

ios() {
  [ "$(uname)" = Darwin ] || { echo "ios: needs macOS + Xcode"; return 1; }
  local plugins=(src/Plugins/iOS/*.mm) sdk target arc f
  for sdk in iphoneos iphonesimulator; do
    target=arm64-apple-ios13.0; [ "$sdk" = iphonesimulator ] && target=arm64-apple-ios13.0-simulator
    for arc in -fobjc-arc -fno-objc-arc; do # Unity's Xcode project builds plugins without ARC; games may turn it on
      for f in "${plugins[@]}"; do
        xcrun -sdk "$sdk" clang++ -target "$target" "$arc" -std=c++17 -Wall -Wextra -Werror -c "$f" \
          -o "$out/$(basename "$f" .mm)-$sdk$arc.o"
      done
    done
  done
  echo "ios: ${#plugins[@]} plugins compile for iphoneos + iphonesimulator, ARC on and off, -Werror"
  local imports defined missing=0 name
  imports="$(perl -0777 -ne 'print "$1\n" while /DllImport\("__Internal"\)\][^;]*?extern\s+[\w?]+\s+(\w+)\(/g' src/*.cs src/Unity/*.cs | sort -u)"
  defined="$(nm -gU "$out"/*-iphoneos-fobjc-arc.o | awk '$2=="T"{print substr($3,2)}' | sort -u)"
  for name in $imports; do
    grep -qx "$name" <<<"$defined" || { echo "ios: FAIL DllImport $name has no symbol in src/Plugins/iOS"; missing=1; }
  done
  [ "$missing" = 0 ] || return 1
  echo "ios: every DllImport has its symbol ($(wc -w <<<"$imports" | tr -d ' '))"
  xcrun -sdk iphonesimulator clang++ -target arm64-apple-ios13.0-simulator -fobjc-arc -std=c++17 -Wall -Werror \
    test/native/ios/Harness.mm "${plugins[@]}" -framework UIKit -framework Foundation -o "$out/harness"
  local sim="${STRAIT_SIM:-}" booted_here=0 rc=0
  if [ -z "$sim" ]; then
    sim="$(xcrun simctl list devices available | awk -F'[()]' '/iPhone/ && /Booted/ {print $2; exit}')"
    if [ -z "$sim" ]; then
      sim="$(xcrun simctl list devices available | awk -F'[()]' '/iPhone/ {print $2; exit}')"
      [ -n "$sim" ] || { echo "ios: FAIL no iPhone simulator installed"; return 1; }
      xcrun simctl boot "$sim"; booted_here=1
    fi
  fi
  xcrun simctl bootstatus "$sim" -b >/dev/null
  xcrun simctl spawn "$sim" "$out/harness" || rc=$?
  [ "$booted_here" = 0 ] || xcrun simctl shutdown "$sim" || true
  return "$rc"
}

android() {
  local sdk="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-$HOME/Library/Android/sdk}}" jar=""
  [ -f "$sdk/platforms/android-34/android.jar" ] && jar="$sdk/platforms/android-34/android.jar"
  [ -n "$jar" ] || jar="$(ls -d "$sdk"/platforms/android-*/android.jar 2>/dev/null | sort -V | tail -1)"
  [ -n "$jar" ] || { echo "android: FAIL no Android SDK platform under $sdk"; return 1; }
  # Google Maven, the same artifact EDM4U resolves from src/Editor/StraitDependencies.xml; pinned by hash.
  local aar="$out/installreferrer-2.2.aar" sum
  curl -sfL https://dl.google.com/dl/android/maven2/com/android/installreferrer/installreferrer/2.2/installreferrer-2.2.aar -o "$aar"
  sum="$( (shasum -a 256 "$aar" 2>/dev/null || sha256sum "$aar") | cut -d' ' -f1)"
  [ "$sum" = 7112e592c429949787c168c5ac62721144a73b649050684557fdbdba5dd3b66a ] || { echo "android: FAIL installreferrer-2.2.aar hash $sum"; return 1; }
  (cd "$out" && unzip -q -o "$aar" classes.jar)
  javac --release 11 -d "$out/jni" test/native/android/JniCheck.java
  echo "android: against $jar + installreferrer 2.2"
  java -cp "$out/jni:$jar:$out/classes.jar" JniCheck
}

case "$what" in
  ios) ios ;;
  android) android ;;
  all) ios; android ;;
  *) echo "usage: $0 [ios|android|all]"; exit 2 ;;
esac
echo "native-check: $what ok"
