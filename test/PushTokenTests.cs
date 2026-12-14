using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Strait;
using Xunit;

namespace Strait.Tests
{
    /// <summary>
    /// Contract B33 (shared-spec ADR 0017, engine ADR 0271): SetPushToken for uninstall tracking.
    /// Port of sdk-react-native/test/push-token.test.ts.
    /// </summary>
    public class PushTokenTests
    {
        private const long Day = 86_400_000;
        private const long T0 = 1_800_000_000_000;
        private const string Tap = "7b0c6a7e-3d1f-4b7a-9c2e-1f0a2b3c4d5e";
        private const string Token = "fcm_token_aaaaaaaaaaaaaaaaaaaa:APA91b";

        private sealed class Rig : IStraitTransport
        {
            public long Now = T0;
            public int Status = 202;
            public readonly MemoryKeyValueStore Store = new MemoryKeyValueStore();
            public readonly List<JsonElement> Pushes = new List<JsonElement>();
            public readonly StraitClient Client;

            public Rig(string platform = "android")
            {
                Client = new StraitClient(new StraitConfig
                {
                    PublishableKey = "st_pub_test_x",
                    Endpoint = "https://acme.strait.link",
                    Storage = Store,
                    Platform = platform,
                    InstallReferrer = () => Task.FromResult<string?>(null),
                    DeviceFields = () => new DeviceFields { ScreenWidth = 411, PixelRatio = 2.625, Language = "en", Timezone = "Asia/Kolkata" },
                    Transport = this,
                    Clock = () => Now,
                });
            }

            public Task<(int Status, string Body)> SendAsync(string method, string url, string? jsonBody)
            {
                if (new Uri(url).AbsolutePath != "/v1/push-token") return Task.FromResult((202, "{}"));
                Pushes.Add(JsonDocument.Parse(jsonBody ?? "{}").RootElement.Clone());
                return Task.FromResult((Status, "{\"ok\":true,\"recorded\":true}"));
            }

            public string? Stored() => Store.GetItemAsync(StraitClient.PushTokenKey).Result;
        }

        private static string? Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetString() : null;

        [Fact]
        public async Task SendsOnceWithInstallTapAgainAfterADayAndANewTokenCarriesTheOld()
        {
            var r = new Rig();
            await r.Store.SetItemAsync(StraitClient.InstallTapKey, StraitCore.InstallTapValue(Tap, T0 - Day));
            await r.Client.SetPushToken(Token);
            await r.Client.SetPushToken(Token);
            Assert.Single(r.Pushes);
            Assert.Equal(Token, Str(r.Pushes[0], "token"));
            Assert.Equal("android", Str(r.Pushes[0], "platform"));
            Assert.Equal(Tap, Str(r.Pushes[0], "clickId"));
            Assert.StartsWith("unity/", Str(r.Pushes[0], "sdkVersion"));
            Assert.Null(Str(r.Pushes[0], "previousToken"));
            Assert.Equal(StraitCore.PushTokenValue(Token, T0), r.Stored());
            r.Now += Day - 1;
            await r.Client.SetPushToken(Token);
            Assert.Single(r.Pushes);
            r.Now += 1;
            await r.Client.SetPushToken(Token);
            Assert.Equal(2, r.Pushes.Count);
            await r.Client.SetPushToken("fcm_token_bbbbbbbbbbbbbbbbbbbb:APA91b");
            Assert.Equal(Token, Str(r.Pushes[2], "previousToken"));
        }

        [Fact]
        public async Task AFailedSendIsNotRememberedAndNoInstallTapMeansNoClickId()
        {
            var r = new Rig { Status = 503 };
            await r.Client.SetPushToken(Token);
            await r.Client.SetPushToken(Token);
            Assert.Equal(2, r.Pushes.Count);
            Assert.Null(Str(r.Pushes[0], "clickId"));
            Assert.Null(r.Stored());
        }

        [Fact]
        public async Task SwitchingOffForgetsTheTokenOnceAndSendsNothingAfter()
        {
            var r = new Rig("ios");
            var apns = new string('a', 64);
            await r.Client.SetPushToken(apns);
            await r.Client.SetEnabled(false);
            var forget = r.Pushes[1];
            Assert.Equal(new[] { "forget", "platform", "publishableKey", "token" }, forget.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.True(forget.GetProperty("forget").GetBoolean());
            Assert.Equal("", r.Stored());
            await r.Client.SetPushToken(apns);
            await r.Client.SetEnabled(false);
            Assert.Equal(2, r.Pushes.Count);
        }

        [Fact]
        public async Task BlankTokensAndOtherPlatformsSendNothing()
        {
            var other = new Rig("other");
            await other.Client.SetPushToken(Token);
            var blank = new Rig();
            await blank.Client.SetPushToken("  ");
            Assert.Empty(other.Pushes.Concat(blank.Pushes));
        }

        [Fact]
        public void PushTokenDueAndIsUninstallCheck()
        {
            Assert.Equal((true, (string?)null), StraitCore.PushTokenDue(null, Token, T0));
            Assert.Equal((true, (string?)null), StraitCore.PushTokenDue("not json", Token, T0));
            Assert.False(StraitCore.PushTokenDue(StraitCore.PushTokenValue(Token, T0), Token, T0 + 1).Send);
            Assert.True(StraitCore.PushTokenDue(StraitCore.PushTokenValue(Token, T0), Token, T0 - 1).Send);
            Assert.Equal((true, (string?)"old_token_000000000000"), StraitCore.PushTokenDue(StraitCore.PushTokenValue("old_token_000000000000", T0), Token, T0));
            Assert.True(StraitCore.IsUninstallCheck(new Dictionary<string, string> { ["strait_uninstall_check"] = "1" }));
            Assert.False(StraitCore.IsUninstallCheck(new Dictionary<string, string> { ["title"] = "Sale" }));
            Assert.False(StraitCore.IsUninstallCheck(null));
        }
    }
}
