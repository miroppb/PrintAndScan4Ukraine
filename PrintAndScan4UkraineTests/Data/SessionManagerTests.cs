using PrintAndScan4Ukraine.Data;
using System.Net;
using System.Net.Http;
using System.Text;

namespace PrintAndScan4Ukraine.Data.Tests
{
    [TestClass]
    public class SessionManagerTests
    {
        private sealed class FakeIdentity : IDeviceIdentityService
        {
            public string Secret { get; set; } = "device-secret";
            public string? Token { get; set; }
            public DateTimeOffset? Expires { get; set; }
            public int ClearCount { get; private set; }

            public string GetOrCreateDeviceSecret() => Secret;
            public void SaveSession(string token, DateTimeOffset expires) { Token = token; Expires = expires; }
            public (string? Token, DateTimeOffset? Expires) LoadSession() => (Token, Expires);
            public void ClearSession() { ClearCount++; Token = null; Expires = null; }
        }

        private sealed class RecordingHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;

            public RecordingHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

            public List<string> Bodies { get; } = [];
            public List<string?> Authorizations { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                Bodies.Add(body);
                Authorizations.Add(request.Headers.Authorization?.Parameter);
                return _respond(request, body);
            }
        }

        private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
            => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        private static SessionManager CreateManager(FakeIdentity identity, RecordingHandler handler)
            => new(identity, new HttpClient(handler) { BaseAddress = new Uri("https://pas4u.test/") });

        [TestMethod]
        public async Task Login_SendsDeviceSecret_AndStoresSessionToken()
        {
            var identity = new FakeIdentity();
            var expires = DateTimeOffset.UtcNow.AddHours(8);
            var handler = new RecordingHandler((_, _) => Json(
                $"{{\"id\":7,\"computername\":\"PC\",\"access\":1,\"lang\":\"en\",\"comment\":\"New\",\"session_token\":\"short-token\",\"session_expires\":\"{expires:o}\"}}"));
            var manager = CreateManager(identity, handler);

            bool ok = await manager.InitializeAsync();

            Assert.IsTrue(ok);
            Assert.IsFalse(manager.IsUsingLegacyKey);
            Assert.AreEqual(7, manager.CurrentUser!.Id);
            Assert.AreEqual("short-token", await manager.GetValidTokenAsync());
            StringAssert.Contains(handler.Bodies[0], "\"device_key\":\"device-secret\"");
            StringAssert.Contains(handler.Bodies[0], "\"computername\"");
            Assert.AreEqual("short-token", identity.Token);
        }

        [TestMethod]
        public async Task Login_WithOldServer_FallsBackToLegacyKey()
        {
            var identity = new FakeIdentity();
            var handler = new RecordingHandler((_, _) => Json(
                "{\"id\":7,\"computername\":\"PC\",\"access\":1,\"lang\":\"en\",\"comment\":\"New\",\"api_key\":\"legacy-key\"}"));
            var manager = CreateManager(identity, handler);

            await manager.InitializeAsync();

            Assert.IsTrue(manager.IsUsingLegacyKey);
            Assert.AreEqual("legacy-key", await manager.GetValidTokenAsync());
        }

        [TestMethod]
        public async Task GetValidToken_RefreshesTokenThatIsAboutToExpire()
        {
            var identity = new FakeIdentity();
            int logins = 0;
            var handler = new RecordingHandler((_, _) =>
            {
                logins++;
                var expires = DateTimeOffset.UtcNow.AddSeconds(10); // inside the 5-minute buffer
                return Json($"{{\"id\":7,\"computername\":\"PC\",\"lang\":\"en\",\"session_token\":\"token{logins}\",\"session_expires\":\"{expires:o}\"}}");
            });
            var manager = CreateManager(identity, handler);

            await manager.InitializeAsync();
            var token = await manager.GetValidTokenAsync();

            Assert.IsTrue(logins >= 2);
            Assert.AreEqual("token" + logins, token);
        }

        private sealed class FixedSession : ISessionManager
        {
            private readonly Queue<string> _tokens;
            public FixedSession(params string[] tokens) => _tokens = new Queue<string>(tokens);
            public PrintAndScan4Ukraine.Model.Users? CurrentUser => null;
            public bool IsUsingLegacyKey => false;
            public Task<bool> InitializeAsync(CancellationToken ct = default) => Task.FromResult(true);
            public Task<string?> GetValidTokenAsync(CancellationToken ct = default)
                => Task.FromResult<string?>(_tokens.Count > 0 ? _tokens.Dequeue() : null);
            public void Invalidate() { }
        }

        [TestMethod]
        public async Task AuthHandler_RefreshesAndRetriesOnUnauthorized()
        {
            var session = new FixedSession("old-token", "new-token");
            var usedTokens = new List<string?>();
            int calls = 0;
            var counting = new DelegatingHandlerStub((request, _) =>
            {
                usedTokens.Add(request.Headers.Authorization?.Parameter);
                calls++;
                return calls == 1 ? Json("{}", HttpStatusCode.Unauthorized) : Json("{}");
            });

            using var client = new HttpClient(new AuthHandler(session, counting));
            var response = await client.GetAsync("https://pas4u.test/packages");

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual(2, calls);
            Assert.AreEqual("old-token", usedTokens[0]);
            Assert.AreEqual("new-token", usedTokens[1]);
        }

        private sealed class DelegatingHandlerStub : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _respond;
            public DelegatingHandlerStub(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) => _respond = respond;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_respond(request, cancellationToken));
        }
    }
}
