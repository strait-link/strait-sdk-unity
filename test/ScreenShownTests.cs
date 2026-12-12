using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Strait;
using Xunit;

namespace Strait.Tests
{
    /// <summary>
    /// B29 (shared-spec ADR 0013): the game confirms the screen it opened for the last link open, once, within 30 s.
    /// Port of sdk-react-native/test/screen-shown.test.ts.
    /// </summary>
    public class ScreenShownTests
    {
        private const string PK = "st_pub_test_x";
        private const string Click = "3f2a9c1e-7b4d-4e8a-9c0f-1a2b3c4d5e6f";
        private const string Direct = "straitlink://shop.example/p/1";
        private const long T = 1_800_000_000_000;

        // ------------------------------------------------------------------ screenNote (pure)

        [Fact]
        public void AValidNameInsideTheWindowGivesTheNote()
        {
            var last = new LinkOpenMark("o-1", T);
            Assert.Equal(30_000, StraitCore.ScreenWindowMs);
            Assert.Equal("ProductScreen", StraitCore.ScreenNote("ProductScreen", last, T + 1200)!.Screen);
            Assert.Equal("o-1", StraitCore.ScreenNote("ProductScreen", last, T + 1200)!.OpenId);
            Assert.Equal("shop/p:slug_v2.detail-x", StraitCore.ScreenNote("shop/p:slug_v2.detail-x", last, T)!.Screen);
            Assert.Equal(new string('S', 64), StraitCore.ScreenNote(new string('S', 64), last, T + StraitCore.ScreenWindowMs)!.Screen);
        }

        [Fact]
        public void AnythingElseIsNull()
        {
            var last = new LinkOpenMark("o-1", T);
            Assert.Null(StraitCore.ScreenNote("ProductScreen", last, T + StraitCore.ScreenWindowMs + 1));
            Assert.Null(StraitCore.ScreenNote("ProductScreen", last, T - 1));
            foreach (var bad in new[] { "", new string('S', 65), "Product Screen", " ProductScreen", "a@b.co", "दुकान", "Shop👟", "A\n", null })
                Assert.Null(StraitCore.ScreenNote(bad, last, T + 1));
            Assert.Null(StraitCore.ScreenNote("ProductScreen", null, T + 1));
            Assert.Null(StraitCore.ScreenNote("ProductScreen", new LinkOpenMark("", T), T + 1));
        }

        // ------------------------------------------------------------------ the client

        private sealed class Reply
        {
            public int Status = 200;
            public string Body = "{}";
            public bool Offline;
        }

        private sealed class FakeEngine : IStraitRetryAfterTransport
        {
            public readonly Dictionary<string, Reply> Routes = new Dictionary<string, Reply>
            {
                ["/v1/match"] = new Reply { Body = "{\"matched\":false}" },
                ["/v1/resolve"] = new Reply { Body = "{\"matched\":true,\"recorded\":true,\"longUrl\":\"https://shop.example/p/1\",\"clickId\":\"" + Click + "\"}" },
                ["/v1/open"] = new Reply { Status = 202, Body = "{\"ok\":true}" },
            };
            public readonly List<(string Path, JsonElement Body)> Calls = new List<(string, JsonElement)>();
            /// <summary>When set, picks the reply from the request body (before the route table).</summary>
            public Func<string, JsonElement, Reply?>? Pick;
            /// <summary>While set, the answer to an open (/v1/resolve, or /v1/open that is not a note) waits for it.</summary>
            public TaskCompletionSource<bool>? Hold;

            public List<JsonElement> Screens()
            {
                lock (Calls) return Calls.Where(c => c.Path == "/v1/open" && c.Body.TryGetProperty("kind", out var k) && k.GetString() == "screen").Select(c => c.Body).ToList();
            }

            public async Task<(int Status, string Body)> SendAsync(string method, string url, string? jsonBody)
            {
                var (status, body, _) = await SendWithRetryAfterAsync(method, url, jsonBody);
                return (status, body);
            }

            public async Task<(int Status, string Body, string? RetryAfter)> SendWithRetryAfterAsync(string method, string url, string? jsonBody)
            {
                var path = new Uri(url).AbsolutePath;
                var json = JsonDocument.Parse(jsonBody ?? "{}").RootElement.Clone();
                lock (Calls) Calls.Add((path, json));
                var hold = Hold;
                if (hold != null && (path == "/v1/resolve" || (path == "/v1/open" && !(json.TryGetProperty("kind", out var k) && k.GetString() == "screen"))))
                    await hold.Task;
                var r = Pick?.Invoke(path, json) ?? (Routes.TryGetValue(path, out var reply) ? reply : new Reply { Status = 404 });
                if (r.Offline) throw new HttpRequestException("Network request failed");
                return (r.Status, r.Body, null);
            }
        }

        private sealed class Harness
        {
            public StraitClient Strait = null!;
            public FakeEngine Engine = new FakeEngine();
            public MemoryKeyValueStore Storage = new MemoryKeyValueStore();
            public List<LinkEvent> Events = new List<LinkEvent>();
            public long Now = T;

            public async Task<List<JsonElement>> Queue() =>
                JsonDocument.Parse(await Storage.GetItemAsync(StraitClient.QueueKey) ?? "[]").RootElement.EnumerateArray().ToList();
        }

        private static Harness Make(bool returning = true, bool waitForConsent = false)
        {
            var h = new Harness();
            if (returning) h.Storage.SetItemAsync(StraitClient.DeferredFlag, "1").Wait(); // not the first launch
            h.Strait = new StraitClient(new StraitConfig
            {
                PublishableKey = PK,
                Endpoint = "https://acme.strait.link",
                Storage = h.Storage,
                Platform = "android",
                InstallReferrer = () => Task.FromResult<string?>(null),
                DeviceFields = () => new DeviceFields { ScreenWidth = 411, PixelRatio = 2.6, Language = "en", Timezone = "Asia/Kolkata" },
                Transport = h.Engine,
                Clock = () => h.Now,
                WaitForConsent = waitForConsent,
            });
            h.Strait.OnLink += e => { lock (h.Events) h.Events.Add(e); };
            return h;
        }

        private static async Task Settle()
        {
            for (int i = 0; i < 20; i++) await Task.Delay(1);
        }

        private static string[] Keys(JsonElement o) => o.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        [Fact]
        public async Task SendsOneNoteForTheLastLinkOpenWithTheScreenAndTheOpenId()
        {
            var h = Make();
            await h.Strait.Start(Direct);
            await Settle();
            h.Now = T + 1500;
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            var note = Assert.Single(h.Engine.Screens());
            Assert.Equal(new[] { "at", "kind", "openId", "platform", "publishableKey", "screen", "sdkVersion" }, Keys(note));
            Assert.Equal(PK, note.GetProperty("publishableKey").GetString());
            Assert.Equal(h.Events[0].Id, note.GetProperty("openId").GetString());
            Assert.Equal("ProductScreen", note.GetProperty("screen").GetString());
            Assert.Equal("android", note.GetProperty("platform").GetString());
            Assert.Equal(T + 1500, note.GetProperty("at").GetInt64());
            Assert.StartsWith("unity/", note.GetProperty("sdkVersion").GetString());
            h.Strait.ScreenShown("ProductScreen"); // a second call for the same open: nothing
            h.Strait.ScreenShown("Other");
            await Settle();
            Assert.Single(h.Engine.Screens());
        }

        [Fact]
        public async Task AShortLinkCountsAndABadNameKeepsTheOpenForAGoodOne()
        {
            var h = Make();
            await h.Strait.Start("https://acme.strait.link/sale");
            await Settle();
            h.Strait.ScreenShown("Product Screen");
            await Settle();
            Assert.Empty(h.Engine.Screens());
            h.Strait.ScreenShown("Sale");
            await Settle();
            var note = Assert.Single(h.Engine.Screens());
            Assert.Equal(h.Events[0].Id, note.GetProperty("openId").GetString());
            Assert.Equal("Sale", note.GetProperty("screen").GetString());
        }

        [Fact]
        public async Task AMatchedDeferredOpenCountsAnUnmatchedCheckDoesNot()
        {
            var h = Make(returning: false);
            h.Engine.Routes["/v1/match"] = new Reply { Body = "{\"matched\":true,\"clickId\":\"" + Click + "\",\"longUrl\":\"https://shop.example/p/1\"}" };
            await h.Strait.Start(null);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Equal("deferred", h.Events[0].Kind);
            Assert.Equal(h.Events[0].Id, Assert.Single(h.Engine.Screens()).GetProperty("openId").GetString());

            var none = Make(returning: false);
            await none.Strait.Start(null);
            await Settle();
            none.Strait.ScreenShown("Home");
            await Settle();
            Assert.Empty(none.Engine.Screens());
        }

        [Fact]
        public async Task NothingAfterTheWindowNothingWithNoLinkOpen()
        {
            var h = Make();
            await h.Strait.Start(null);
            h.Strait.ScreenShown("Home");
            var late = Make();
            await late.Strait.Start(Direct);
            await Settle();
            late.Now = T + StraitCore.ScreenWindowMs + 1;
            late.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Empty(h.Engine.Screens());
            Assert.Empty(late.Engine.Screens());
        }

        [Fact]
        public async Task ANewLinkOpenReplacesTheOldOne()
        {
            var h = Make();
            await h.Strait.Start(Direct);
            h.Now = T + 5000;
            await h.Strait.HandleUrl("straitlink://shop.example/p/2");
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Equal(2, h.Events.Count);
            Assert.Equal(h.Events[1].Id, Assert.Single(h.Engine.Screens()).GetProperty("openId").GetString());
        }

        [Fact]
        public async Task NoAnswerQueuesItsOwnEntryThenFlushes400EndsIt()
        {
            var h = Make();
            h.Engine.Routes["/v1/open"] = new Reply { Offline = true };
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            var id = h.Events[0].Id;
            var q = await h.Queue();
            Assert.Equal(new[] { (id, "direct"), (id, "screen") }, q.Select(e => (e.GetProperty("openId").GetString(), e.GetProperty("kind").GetString())).ToArray());
            Assert.Equal(new[] { "at", "kind", "openId", "platform", "screen", "sdkVersion", "type" }, Keys(q[1]));
            Assert.Equal("screen", q[1].GetProperty("type").GetString());
            Assert.Equal("ProductScreen", q[1].GetProperty("screen").GetString());
            Assert.Equal(T, q[1].GetProperty("at").GetInt64());
            h.Engine.Routes["/v1/open"] = new Reply { Status = 202, Body = "{\"ok\":true}" };
            await h.Strait.FlushOpenReports();
            Assert.Empty(await h.Queue());
            var sent = h.Engine.Screens().Last();
            Assert.Equal(new[] { "at", "kind", "openId", "platform", "publishableKey", "screen", "sdkVersion" }, Keys(sent));
            Assert.Equal(id, sent.GetProperty("openId").GetString());
            Assert.Equal(T, sent.GetProperty("at").GetInt64());

            // An engine without ADR 0129 answers 400: done, nothing queued.
            var old = Make();
            old.Engine.Routes["/v1/open"] = new Reply { Status = 400, Body = "{\"error\":\"invalid_kind\"}" };
            await old.Strait.Start(Direct);
            await Settle();
            old.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Single(old.Engine.Screens());
            Assert.DoesNotContain(await old.Queue(), e => e.GetProperty("kind").GetString() == "screen");
        }

        // R1 (ADR 0013 "Never ahead of its open"): the engine drops a note whose open it has not stored.

        private static (string?, string?)[] OpenIdKind(IEnumerable<JsonElement> es) =>
            es.Select(e => (e.GetProperty("openId").GetString(), e.GetProperty("kind").GetString())).ToArray();

        [Fact]
        public async Task OpenQueuedOfflineTheNoteIsNotSentItWaitsBehindTheOpen()
        {
            var h = Make();
            h.Engine.Routes["/v1/open"] = new Reply { Offline = true };
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Empty(h.Engine.Screens()); // no kind:screen request while its open is queued
            var id = h.Events[0].Id;
            Assert.Equal(new (string?, string?)[] { (id, "direct"), (id, "screen") }, OpenIdKind(await h.Queue()));
        }

        [Fact]
        public async Task FlushWithTheEngineBackSendsTheOpenThenTheNote()
        {
            var h = Make();
            h.Engine.Routes["/v1/open"] = new Reply { Offline = true };
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            h.Engine.Routes["/v1/open"] = new Reply { Status = 202, Body = "{\"ok\":true}" };
            int from;
            lock (h.Engine.Calls) from = h.Engine.Calls.Count;
            await h.Strait.FlushOpenReports();
            var id = h.Events[0].Id;
            List<JsonElement> sent;
            lock (h.Engine.Calls) sent = h.Engine.Calls.Skip(from).Where(c => c.Path == "/v1/open").Select(c => c.Body).ToList();
            Assert.Equal(new (string?, string?)[] { (id, "direct"), (id, "screen") }, OpenIdKind(sent));
            Assert.Empty(await h.Queue());
        }

        [Fact]
        public async Task FlushWhereTheOpenFailsAgainKeepsTheNoteUnsent()
        {
            var h = Make();
            h.Engine.Routes["/v1/open"] = new Reply { Offline = true };
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            // The open gets a 503 again; the note alone would get a 202.
            h.Engine.Pick = (path, body) => path != "/v1/open" ? null
                : body.GetProperty("kind").GetString() == "screen" ? new Reply { Status = 202, Body = "{}" } : new Reply { Status = 503 };
            await h.Strait.FlushOpenReports();
            Assert.Empty(h.Engine.Screens());
            Assert.Equal(new[] { "direct", "screen" }, (await h.Queue()).Select(e => e.GetProperty("kind").GetString()).ToArray());
        }

        [Fact]
        public async Task ANoteQueuedAheadOfItsOpenIsStillHeldBack()
        {
            var h = Make();
            await h.Storage.SetItemAsync(StraitClient.QueueKey,
                "[{\"type\":\"screen\",\"openId\":\"o-1\",\"kind\":\"screen\",\"screen\":\"S\",\"platform\":\"android\",\"at\":" + T + "}," +
                "{\"openId\":\"o-1\",\"kind\":\"direct\",\"route\":\"app_link\",\"appState\":\"cold\",\"platform\":\"android\",\"matched\":true,\"firstLaunch\":false,\"at\":" + T + "}]");
            h.Engine.Routes["/v1/open"] = new Reply { Status = 503 };
            await h.Strait.FlushOpenReports();
            Assert.Empty(h.Engine.Screens());
            Assert.Equal(2, (await h.Queue()).Count);
        }

        [Fact]
        public async Task OpenSentFineTheNoteIsSentAtOnce()
        {
            var h = Make();
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Single(h.Engine.Screens());
            Assert.Empty(await h.Queue());
        }

        // R1 second pass (ADR 0013 "In flight counts as pending"): the open is pending until the engine answers it.
        private static async Task<Harness> NoteWhileOpenInFlight(int status)
        {
            var h = Make();
            h.Engine.Hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await Settle();
            Assert.Empty(h.Engine.Screens()); // no kind:screen request while its open is in flight
            h.Engine.Routes["/v1/open"] = new Reply { Status = status, Body = "{}" };
            h.Engine.Hold.SetResult(true);
            await Settle();
            return h;
        }

        [Fact]
        public async Task OpenInFlightThen2xxTheNoteGoesRightAfterIt()
        {
            var h = await NoteWhileOpenInFlight(202);
            var id = h.Events[0].Id;
            List<JsonElement> sent;
            lock (h.Engine.Calls) sent = h.Engine.Calls.Where(c => c.Path == "/v1/open").Select(c => c.Body).ToList();
            Assert.Equal(new (string?, string?)[] { (id, "direct"), (id, "screen") }, OpenIdKind(sent));
            Assert.Empty(await h.Queue());
        }

        [Fact]
        public async Task OpenInFlightThen5xxTheNoteIsQueuedBehindTheOpen()
        {
            var h = await NoteWhileOpenInFlight(503);
            Assert.Empty(h.Engine.Screens());
            Assert.Equal(new[] { "direct", "screen" }, (await h.Queue()).Select(e => e.GetProperty("kind").GetString()).ToArray());
        }

        [Fact]
        public async Task OpenInFlightThen4xxTheNoteMayGo()
        {
            var h = await NoteWhileOpenInFlight(400);
            Assert.Single(h.Engine.Screens());
        }

        [Fact]
        public async Task ShortLinkANoteMadeWhileTheResolveIsOutWaitsForItsAnswer()
        {
            var h = Make();
            await h.Strait.Start(null);
            await Settle();
            h.Engine.Hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handled = h.Strait.HandleUrl("https://acme.strait.link/sale");
            await Settle();
            h.Strait.ScreenShown("Sale");
            await Settle();
            Assert.Empty(h.Engine.Screens());
            h.Engine.Hold.SetResult(true);
            await handled;
            await Settle();
            Assert.Single(h.Engine.Screens());
        }

        [Fact]
        public async Task OffOrWaitingForConsentSendsAndKeepsNothing()
        {
            var h = Make(waitForConsent: true);
            await h.Strait.Start(Direct);
            await Settle();
            h.Strait.ScreenShown("ProductScreen");
            await h.Strait.SetEnabled(true);
            h.Strait.ScreenShown("ProductScreen"); // the open came while pending: no link open was reported
            await Settle();
            Assert.Empty(h.Engine.Screens());

            var b = Make();
            await b.Strait.Start(Direct);
            await Settle();
            await b.Strait.SetEnabled(false);
            b.Strait.ScreenShown("ProductScreen");
            await b.Strait.SetEnabled(true);
            b.Strait.ScreenShown("ProductScreen"); // opting out forgot the open
            await Settle();
            Assert.Empty(b.Engine.Screens());
            Assert.DoesNotContain("screen", await b.Storage.GetItemAsync(StraitClient.QueueKey) ?? "");
        }
    }
}
