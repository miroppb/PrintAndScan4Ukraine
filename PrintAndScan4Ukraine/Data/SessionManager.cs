using CodingSeb.Localization;
using miroppb;
using Newtonsoft.Json.Linq;
using PrintAndScan4Ukraine.Model;
using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Data
{
    public interface ISessionManager
    {
        Users? CurrentUser { get; }
        bool IsUsingLegacyKey { get; }
        Task<bool> InitializeAsync(CancellationToken cancellationToken = default);
        Task<string?> GetValidTokenAsync(CancellationToken cancellationToken = default);
        void Invalidate();
    }

    /// <summary>
    /// Bootstraps authentication with the device secret and keeps a short-lived
    /// session token fresh. Works against old servers too: if /get-user returns
    /// an api_key instead of a session token, that key is used as before.
    /// </summary>
    public sealed class SessionManager : ISessionManager
    {
        private static readonly TimeSpan RefreshBuffer = TimeSpan.FromMinutes(5);
        private readonly IDeviceIdentityService _identity;
        private readonly HttpClient _bootstrapClient;
        private readonly SemaphoreSlim _gate = new(1, 1);

        private string? _token;
        private DateTimeOffset _expires = DateTimeOffset.MinValue;
        private bool _isLegacy;

        public static SessionManager Instance { get; } = new(
            new DeviceIdentityService(),
            new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                MaxConnectionsPerServer = 2
            })
            {
                BaseAddress = new Uri(Secrets.ApiBaseUrl.TrimEnd('/') + "/"),
                Timeout = TimeSpan.FromSeconds(30)
            });

        public SessionManager(IDeviceIdentityService identity, HttpClient bootstrapClient)
        {
            _identity = identity;
            _bootstrapClient = bootstrapClient;
            if (_bootstrapClient.BaseAddress == null)
                _bootstrapClient.BaseAddress = new Uri(Secrets.ApiBaseUrl.TrimEnd('/') + "/");
        }

        public Users? CurrentUser { get; private set; }
        public bool IsUsingLegacyKey => _isLegacy;

        public async Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var cached = _identity.LoadSession();
                if (!string.IsNullOrWhiteSpace(cached.Token) && cached.Expires.HasValue &&
                    cached.Expires.Value > DateTimeOffset.UtcNow.Add(RefreshBuffer))
                {
                    _token = cached.Token;
                    _expires = cached.Expires.Value;
                }

                try
                {
                    return await LoginUnsafeAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Server unreachable: a still-valid cached token can be used.
                    Libmiroppb.Log(ex, "Login failed; using cached session token");
                    return !string.IsNullOrEmpty(_token);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<string?> GetValidTokenAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_isLegacy)
                    return _token;

                if (string.IsNullOrWhiteSpace(_token) || _expires <= DateTimeOffset.UtcNow.Add(RefreshBuffer))
                    await LoginUnsafeAsync(cancellationToken).ConfigureAwait(false);

                return _token;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Invalidate()
        {
            _token = null;
            _expires = DateTimeOffset.MinValue;
            _identity.ClearSession();
        }

        private async Task<bool> LoginUnsafeAsync(CancellationToken cancellationToken)
        {
            string deviceSecret = _identity.GetOrCreateDeviceSecret();
#if DEBUG
            bool isDev = true;
#else
            bool isDev = false;
#endif
            var payload = new
            {
                computername = Environment.MachineName,
                version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0",
                lang = CultureInfo.InstalledUICulture.Name,
                is_dev = isDev,
                device_key = deviceSecret
            };
            var content = new StringContent(
                Newtonsoft.Json.JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");

            using var response = await _bootstrapClient.PostAsync("/get-user", content, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                Libmiroppb.Log($"Device login failed: {(int)response.StatusCode} - {body}", Libmiroppb.LogType.Error);
                return false;
            }

            var data = JObject.Parse(body);
            CurrentUser = data.ToObject<Users>() ?? new Users();

            // Old server: it ignored device_key and returned the long-lived key.
            string? legacyKey = (string?)data["api_key"];
            if (!string.IsNullOrWhiteSpace(legacyKey))
            {
                _isLegacy = true;
                _token = legacyKey;
                _expires = DateTimeOffset.MaxValue;
                Secrets.ApiKey = legacyKey;
                Libmiroppb.Log("Using legacy API key returned by the server");
                return true;
            }

            string? sessionToken = (string?)data["session_token"];
            string? expiresText = (string?)data["session_expires"];
            if (string.IsNullOrWhiteSpace(sessionToken) ||
                !DateTimeOffset.TryParse(expiresText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var expires))
            {
                Libmiroppb.Log("Server returned neither a session token nor a legacy API key", Libmiroppb.LogType.Error);
                return false;
            }

            _isLegacy = false;
            _token = sessionToken;
            _expires = expires;
            Secrets.ApiKey = string.Empty;
            _identity.SaveSession(sessionToken, expires);
            return true;
        }
    }
}
