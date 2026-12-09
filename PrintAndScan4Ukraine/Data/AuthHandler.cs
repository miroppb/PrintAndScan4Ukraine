using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Data
{
    /// <summary>
    /// Adds the current session token to every API request. A 401 triggers one
    /// silent refresh and retry, so an expired key never reaches the user.
    /// </summary>
    public sealed class AuthHandler : DelegatingHandler
    {
        private readonly ISessionManager _session;

        public AuthHandler(ISessionManager session, HttpMessageHandler innerHandler) : base(innerHandler)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization == null)
            {
                var token = await _session.GetValidTokenAsync(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(token))
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Unauthorized || request.Headers.Authorization == null)
                return response;

            string usedToken = request.Headers.Authorization.Parameter ?? string.Empty;
            _session.Invalidate();

            var fresh = await _session.GetValidTokenAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(fresh) || fresh == usedToken)
                return response;

            response.Dispose();
            var retry = await CloneAsync(request, cancellationToken).ConfigureAwait(false);
            retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fresh);
            return await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri)
            {
                Version = request.Version
            };

            if (request.Content != null)
            {
                var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                clone.Content = new ByteArrayContent(bytes);
                foreach (var header in request.Content.Headers)
                    clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            foreach (var header in request.Headers)
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);

            return clone;
        }
    }
}
