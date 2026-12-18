using PrintAndScan4Ukraine.Data;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4UkraineTests.Fakes
{
    /// <summary>
    /// An <see cref="IApiService"/> for tests that do not perform real HTTP
    /// calls. Any request is a test failure, which makes accidental network
    /// access obvious.
    /// </summary>
    public sealed class FakeApiService : IApiService
    {
        public FakeApiService()
        {
            Client = new HttpClient(new NoRequestHandler())
            {
                BaseAddress = new Uri("https://pas4u.test/")
            };
        }

        public HttpClient Client { get; }

        private sealed class NoRequestHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => throw new InvalidOperationException($"Unexpected HTTP request: {request.Method} {request.RequestUri}");
        }
    }
}
