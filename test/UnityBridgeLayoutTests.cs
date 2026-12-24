using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Strait.Tests
{
    /// <summary>
    /// GAP-19 (docs/adr/0002-unity-native-bridges.md): the Unity bridges ship in the package and are wired the way
    /// Unity and Xcode need. These guard the joins CI can't run (no Unity editor, no device): the package lists the new
    /// folders, the bridge assembly references the core one, every iOS DllImport has its C symbol in the .mm (a missing
    /// one is a link error only in the game's Xcode build), and EDM4U adds the library the Android bridge calls.
    /// </summary>
    public class UnityBridgeLayoutTests
    {
        private static readonly string Src = FindSrc();

        private static string FindSrc()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "package.json"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src");
        }

        private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Src }.Concat(parts).ToArray()));

        [Fact]
        public void PackageShipsTheBridgeFolders()
        {
            using var doc = JsonDocument.Parse(Read("package.json"));
            var files = doc.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetString()).ToList();
            foreach (var f in new[] { "Unity", "Unity.meta", "Editor", "Editor.meta", "Plugins", "Plugins.meta" }) Assert.Contains(f, files);
        }

        [Fact]
        public void BridgeAssemblyReferencesTheCoreAssembly()
        {
            using var core = JsonDocument.Parse(Read("Strait.Sdk.asmdef"));
            using var unity = JsonDocument.Parse(Read("Unity", "Strait.Sdk.Unity.asmdef"));
            Assert.True(core.RootElement.GetProperty("noEngineReferences").GetBoolean()); // the core stays Unity-free (dotnet test)
            Assert.False(unity.RootElement.GetProperty("noEngineReferences").GetBoolean());
            var refs = unity.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToList();
            Assert.Contains(core.RootElement.GetProperty("name").GetString(), refs);
        }

        [Fact]
        public void EveryIosImportHasItsSymbolInThePlugin()
        {
            var cs = Read("Unity", "StraitUnity.cs");
            var mm = Read("Plugins", "iOS", "StraitDevice.mm");
            var imports = Regex.Matches(cs, @"DllImport\(""__Internal""\)\][^;]*?extern\s+\w+\s+(\w+)\(").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(4, imports.Count);
            foreach (var name in imports) Assert.Matches(new Regex(@"\b" + name + @"\(\)\s*\{"), mm);
            // Prefixed, so the 0.9.x Quick start sample's own StraitDevice.mm (_StraitScreenScale, ...) never collides.
            Assert.All(imports, n => Assert.StartsWith("StraitDevice_", n));
        }

        [Fact]
        public void Edm4uAddsTheInstallReferrerLibraryTheAndroidBridgeCalls()
        {
            var xml = Read("Editor", "StraitDependencies.xml");
            Assert.Contains(@"spec=""com.android.installreferrer:installreferrer:2.2""", xml);
            var cs = Read("Unity", "StraitUnity.cs");
            Assert.Contains("com.android.installreferrer.api.InstallReferrerClient", cs);
            Assert.Contains("com.android.installreferrer.api.InstallReferrerStateListener", cs);
            // AndroidJavaProxy calls the Java interface's methods by name.
            Assert.Contains("public void onInstallReferrerSetupFinished(int responseCode)", cs);
            Assert.Contains("public void onInstallReferrerServiceDisconnected()", cs);
        }

        [Fact]
        public void EveryAndroidNameTheBridgeUsesIsCheckedByJniCheck()
        {
            // scripts/native-check.sh runs test/native/android/JniCheck.java against android.jar and Install Referrer
            // 2.2; this keeps it in step: every string literal in StraitUnity.cs's Android blocks (class, method and
            // field names) must appear in it, so a renamed or new JNI call can't skip the check.
            var cs = Read("Unity", "StraitUnity.cs");
            var java = File.ReadAllText(Path.Combine(Src, "..", "test", "native", "android", "JniCheck.java"));
            var blocks = Regex.Matches(cs, @"#if UNITY_ANDROID && !UNITY_EDITOR\r?\n(.*?)\r?\n\s*#(?:elif|else|endif)", RegexOptions.Singleline);
            Assert.True(blocks.Count >= 5, "Android blocks found: " + blocks.Count);
            var names = blocks.SelectMany(b => Regex.Matches(b.Groups[1].Value, @"""([A-Za-z_][\w.$]*)""").Select(m => m.Groups[1].Value)).Distinct().ToList();
            Assert.Contains("getInstallReferrer", names);
            foreach (var name in names) Assert.True(java.Contains("\"" + name + "\""), name + " is not checked by JniCheck.java");
        }

        [Fact]
        public void CoreBuildLeavesTheBridgesToUnity()
        {
            var csproj = Read("Strait.Signature.csproj");
            Assert.Contains(@"<Compile Remove=""Unity/**"" />", csproj);
        }
    }
}
