using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace PrintAndScan4Ukraine.Data
{
    public interface IApiService
    {
        HttpClient Client { get; }
    }

    public class ApiService : IApiService
    {
        public HttpClient Client { get; }

        private static SocketsHttpHandler CreateHandler() => new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 10,
            EnableMultipleHttp2Connections = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };

        private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler, disposeHandler: true)
        {
            BaseAddress = new Uri(AppSettingsManager.ApiBaseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        /// <summary>
        /// Legacy constructor used by tests and old call sites: a fixed Bearer
        /// token with no automatic refresh.
        /// </summary>
        public ApiService(string? token = null)
        {
            Client = CreateClient(CreateHandler());
            if (!string.IsNullOrWhiteSpace(token))
                Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        /// <summary>
        /// Preferred constructor: adds/refreshes the session token per request.
        /// </summary>
        public ApiService(ISessionManager sessionManager)
        {
            Client = CreateClient(new AuthHandler(sessionManager, CreateHandler()));
        }

        public static ApiService Create() => new(SessionManager.Instance);
    }
}
