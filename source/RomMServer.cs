using Graviton.Models.Notifications;
using Graviton.Notifications;

using Playnite;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Graviton
{
    public sealed class RawClientResponse : IDisposable
    {
        private readonly HttpResponseMessage _response;

        public HttpStatusCode Status => _response.StatusCode;
        public HttpContent Content => _response.Content;

        public RawClientResponse(HttpResponseMessage response)
        {
            _response = response;
        }

        public void Dispose()
        {
            _response.Dispose();
        }
    }

    public interface IRomMServer
    {
        void AddHeader(string name, string value);
        void RemoveHeader(string name);
        void ConfigureBasicAuth(string username, string password);
        void ConfigureClientToken(string clientToken);
        void ConfigureTimeout(int seconds);

        Task<JsonDocument?> GETAsync(string APIPath, bool PublicEndpoint = false);
        Task<JsonDocument?> POSTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<JsonDocument?> POSTAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<JsonDocument?> PUTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<JsonDocument?> PUTAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<JsonDocument?> PATCHAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<JsonDocument?> PATCHAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<JsonDocument?> DELETEAsync(string APIPath, bool PublicEndpoint = false);
        Task<JsonDocument?> HEADAsync(string APIPath, bool PublicEndpoint = false);


        Task<RawClientResponse?> RawGETAsync(string APIPath, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPOSTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPOSTAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPUTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPUTAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPATCHAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawPATCHAsync(string APIPath, object json, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawDELETEAsync(string APIPath, bool PublicEndpoint = false);
        Task<RawClientResponse?> RawHEADAsync(string APIPath, bool PublicEndpoint = false);
    }

    internal class RomMServer : IRomMServer
    {
        private IGravitonContext _plugin;
        private IPlayniteApi _playniteAPI;
        private GravitonLogger _logger;


        private readonly Func<HttpClient> _httpClientFactory;
        private HttpClient httpClient;

        private string Host => _plugin?.Settings.Host ?? "";

        public RomMServer(IGravitonContext plugin, IPlayniteApi playniteAPI, GravitonLogger logger) : this(plugin, playniteAPI, logger, () => new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })) {}

        internal RomMServer(IGravitonContext plugin, IPlayniteApi playniteAPI, GravitonLogger logger, Func<HttpClient> httpClientFactory)
        {
            _plugin = plugin;
            _playniteAPI = playniteAPI;
            _logger = logger;
            _httpClientFactory = httpClientFactory;
            httpClient = _httpClientFactory();

            httpClient.DefaultRequestHeaders.Accept.Clear();
            httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            httpClient.Timeout = TimeSpan.FromSeconds(_plugin.Settings.ServerTimeout);
        }

        public void AddHeader(string name, string value)
        {
            if (!httpClient.DefaultRequestHeaders.Contains(name))
            {
                httpClient.DefaultRequestHeaders.Add(name, value);
                _logger?.Trace($"Added header: {name}");
            }

                
        }
        public void RemoveHeader(string name)
        {
            if (httpClient.DefaultRequestHeaders.Contains(name))
            {
                httpClient.DefaultRequestHeaders.Remove(name);
                _logger?.Trace($"Removed header: {name}");
            }
                
        }

        public void ConfigureBasicAuth(string username, string password)
        {
            httpClient.DefaultRequestHeaders.Authorization = null;
            var base64Credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64Credentials);
            foreach (var header in _plugin!.Settings.CustomHeaders.Where(x => x.Enabled))
            {
                httpClient.DefaultRequestHeaders.Remove(header.Name);
                httpClient.DefaultRequestHeaders.Add(header.Name, header.Value);
            }

            _logger?.Trace($"Configured RomMServer to use basic auth");
        }
        public void ConfigureClientToken(string clientToken)
        {
            httpClient.DefaultRequestHeaders.Authorization = null;
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", clientToken);
            foreach (var header in _plugin!.Settings.CustomHeaders.Where(x => x.Enabled))
            {
                httpClient.DefaultRequestHeaders.Remove(header.Name);
                httpClient.DefaultRequestHeaders.Add(header.Name, header.Value);
            }

            _logger?.Trace($"Configured RomMServer to use client token auth");
        }

        public void ConfigureTimeout(int seconds)
        {
            var newClient = _httpClientFactory();
            newClient.Timeout = TimeSpan.FromSeconds(seconds);

            newClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            newClient.DefaultRequestHeaders.Authorization = httpClient.DefaultRequestHeaders.Authorization;

            foreach (var header in _plugin!.Settings.CustomHeaders.Where(x => x.Enabled))
            {
                newClient.DefaultRequestHeaders.Add(header.Name, header.Value);
            }

            httpClient = newClient;
        }

        private async Task<JsonDocument?> ExecuteAsync(string apiPath, bool PublicEndpoint, Func < Task<HttpResponseMessage>> send, string nofiyType, string locFailedMessage)
        {
            if (_plugin!.Settings.AccountState.LastAuthenticated == null && !PublicEndpoint)
            {
                GravitonNotify.Notify("graviton.authenticated.failed", Loc.GetString("Reauthenticate"), GravitonSeverity.Error);
                _plugin.Settings.AccountState.User = "----";
                _plugin.Settings.AccountState.UserType = "----";
                _plugin.Settings.AccountState.LastAuthenticated = null;
                return null;
            }

            HttpResponseMessage? response = null;
            Stream? content = null;
            try
            {
                _logger?.Trace($"Sending request for {apiPath}");
                response = await send();
                content = await response.Content.ReadAsStreamAsync();
                _logger?.Trace($"Read response from server");

                response.EnsureSuccessStatusCode();

                if (content.Length <= 0)
                    return null;

                _plugin.Settings.AccountState.AuthenticateFailed = HttpStatusCode.OK;
                return await JsonDocument.ParseAsync(content);
            }
            catch (Exception ex)
            {
                if (response == null || response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                {
                    _plugin.Settings.AccountState.AuthenticateFailed = response?.StatusCode;

                    if (response?.StatusCode == HttpStatusCode.Unauthorized || response?.StatusCode == HttpStatusCode.Forbidden)
                    {
                        _plugin.Account!.ResetLocalAccountState();
                        _plugin.Settings.AccountState.AuthenticateFailed = response?.StatusCode;
                    }
                }

                if (response != null && (int)response.StatusCode > 399 && (int)response.StatusCode < 500 && content?.Length > 0)
                {
                    var body = new StreamReader(content!, Encoding.UTF8).ReadToEnd();
                    var displayMessage = ExtractErrorResponse(body);

                    GravitonNotify.Notify("graviton.request.4xx", Loc.GetString("ServerResponded", ("Message", displayMessage)), GravitonSeverity.Error);
                    _logger?.Error($"Path: {apiPath}\nRaw Details: {body}");
                }
                else
                {
                    GravitonNotify.Notify(nofiyType, $"{Loc.GetString(locFailedMessage, [("APIPath", apiPath)])} - {ex.Message}", GravitonSeverity.Error, ex);
                }

                return null;
            }
        }

        private async Task<RawClientResponse?> ExecuteRawAsync(string apiPath, bool PublicEndpoint, Func<Task<HttpResponseMessage>> send, string nofiyType, string locFailedMessage)
        {
            if (_plugin!.Settings.AccountState.LastAuthenticated == null && !PublicEndpoint)
            {
                GravitonNotify.Notify("graviton.authenticated.failed", Loc.GetString("Reauthenticate"), GravitonSeverity.Error);
                _plugin.Settings.AccountState.User = "----";
                _plugin.Settings.AccountState.UserType = "----";
                _plugin.Settings.AccountState.LastAuthenticated = null;
                return null;
            }

            try
            {
                _logger?.Trace($"Sending request for {apiPath}");
                var response = await send();
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    _plugin.Account!.ResetLocalAccountState();
                    _plugin.Settings.AccountState.AuthenticateFailed = response.StatusCode;
                }
                else if (response.IsSuccessStatusCode)
                {
                    _plugin.Settings.AccountState.AuthenticateFailed = HttpStatusCode.OK;
                }

                return new RawClientResponse(response);
            }
            catch (Exception ex)
            {
                GravitonNotify.Notify(nofiyType, $"{Loc.GetString(locFailedMessage, [("APIPath", apiPath)])} - {ex.Message}", GravitonSeverity.Error, ex);
                return null;
            }
        }

        public Task<JsonDocument?> GETAsync(string APIPath, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.GetAsync($"{Host}{APIPath}"), "graviton.GET.failed", "GETFailed");
        public Task<JsonDocument?> POSTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PostAsync($"{Host}{APIPath}", content), "graviton.POST.failed", "POSTFailed");
        public Task<JsonDocument?> POSTAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PostAsJsonAsync($"{Host}{APIPath}", json), "graviton.POST.failed", "POSTFailed");
        public Task<JsonDocument?> PUTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PutAsync($"{Host}{APIPath}", content), "graviton.PUT.failed", "PUTFailed");
        public Task<JsonDocument?> PUTAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PutAsJsonAsync($"{Host}{APIPath}", json), "graviton.PUT.failed", "PUTFailed");
        public Task<JsonDocument?> PATCHAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PatchAsync($"{Host}{APIPath}", content), "graviton.PATCH.failed", "PATCHFailed");
        public Task<JsonDocument?> PATCHAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.PatchAsJsonAsync($"{Host}{APIPath}", json), "graviton.PATCH.failed", "PATCHFailed");
        public Task<JsonDocument?> DELETEAsync(string APIPath, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.DeleteAsync($"{Host}{APIPath}"), "graviton.DELETE.failed", "DELETEFailed");
        public Task<JsonDocument?> HEADAsync(string APIPath, bool PublicEndpoint = false) => ExecuteAsync(APIPath, PublicEndpoint, () => httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"{Host}{APIPath}")), "graviton.HEAD.failed", "HEADFailed");


        public Task<RawClientResponse?> RawGETAsync(string APIPath, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.GetAsync($"{Host}{APIPath}", HttpCompletionOption.ResponseHeadersRead), "graviton.GET.failed", "GETFailed");
        public Task<RawClientResponse?> RawPOSTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PostAsync($"{Host}{APIPath}", content), "graviton.POST.failed", "POSTFailed");
        public Task<RawClientResponse?> RawPOSTAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PostAsJsonAsync($"{Host}{APIPath}", json), "graviton.POST.failed", "POSTFailed");
        public Task<RawClientResponse?> RawPUTAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PutAsync($"{Host}{APIPath}", content), "graviton.PUT.failed", "PUTFailed");
        public Task<RawClientResponse?> RawPUTAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PutAsJsonAsync($"{Host}{APIPath}", json), "graviton.PUT.failed", "PUTFailed");
        public Task<RawClientResponse?> RawPATCHAsync(string APIPath, HttpContent? content, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PatchAsync($"{Host}{APIPath}", content), "graviton.PATCH.failed", "PATCHFailed");
        public Task<RawClientResponse?> RawPATCHAsync(string APIPath, object json, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.PatchAsJsonAsync($"{Host}{APIPath}", json), "graviton.PATCH.failed", "PATCHFailed");
        public Task<RawClientResponse?> RawDELETEAsync(string APIPath, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.DeleteAsync($"{Host}{APIPath}"), "graviton.DELETE.failed", "DELETEFailed");
        public Task<RawClientResponse?> RawHEADAsync(string APIPath, bool PublicEndpoint = false) => ExecuteRawAsync(APIPath, PublicEndpoint, () => httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"{Host}{APIPath}")), "graviton.HEAD.failed", "HEADFailed");


        private string ExtractErrorResponse(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);

                if (!doc.RootElement.TryGetProperty("detail", out var detail))
                    return body;

                if (detail.ValueKind == JsonValueKind.String)
                    return detail.GetString() ?? body;

                if (detail.ValueKind == JsonValueKind.Array)
                {
                    var messages = new List<string>();
                    foreach (var item in detail.EnumerateArray())
                    {
                        string field = "field";
                        if (item.TryGetProperty("loc", out var loc) && loc.ValueKind == JsonValueKind.Array)
                        {
                            field = string.Join(".", loc.EnumerateArray().Select(x =>
                                x.ValueKind == JsonValueKind.String ? x.GetString() : x.ToString()));
                        }

                        string msg = item.TryGetProperty("msg", out var m) ? (m.GetString() ?? "invalid") : "invalid";
                        messages.Add($"{field}: {msg}");
                    }

                    return messages.Count > 0 ? string.Join("; ", messages) : body;
                }

                return body;
            }
            catch (JsonException)
            {
                return body;
            }
        }
    }
}
