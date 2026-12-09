using miroppb;
using Newtonsoft.Json;
using PrintAndScan4Ukraine.Model;
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Data
{
    public class APIMainDataProvider(IApiService apiService) : IMainDataProvider
    {
        private readonly HttpClient _httpClient = apiService.Client;

        public async Task<Users> GetUserFromComputerNameAsync(string computerName, CancellationToken cancellationToken = default)
        {
            // Authentication is handled by SessionManager. It sends the device
            // secret to /get-user, stores the short-lived token, and falls back
            // to a legacy api_key when talking to an old server.
            var session = SessionManager.Instance;
            await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
            return session.CurrentUser ?? new Users();
        }

        public async Task Heartbeat(Users user, CancellationToken cancellationToken = default)
        {
            try
            {
                var requestBody = new
                {
                    id = user.Id,
                    // Send a naive datetime (no time-zone offset) so MySQL can store it.
                    lastcheckin = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                var content = new StringContent(JsonConvert.SerializeObject(requestBody), Encoding.UTF8, "application/json");

                using var request = new HttpRequestMessage(HttpMethod.Post, "/heartbeat") { Content = content };
                if (!string.IsNullOrEmpty(Secrets.ApiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secrets.ApiKey);
                }

                var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Heartbeat failed: {response.StatusCode} - {error}");
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in Heartbeat");
            }
        }
    }
}