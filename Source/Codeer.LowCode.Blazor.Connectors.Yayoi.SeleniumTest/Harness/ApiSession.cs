using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Harness
{
    /// <summary>
    /// ブラウザを使わずに Web アプリの API を呼ぶ (ログインの Cookie と antiforgery のトークンを持つ)。
    /// 同時に送る要求や、画面のファイルが配られない環境 (Development 以外) で起動したサーバーを呼ぶのに使う。
    /// </summary>
    sealed class ApiSession : IDisposable
    {
        const string AntiforgeryName = "X-ANTIFORGERY-TOKEN";

        readonly CookieContainer _cookies = new();
        readonly HttpClient _http;
        readonly Uri _baseUri;

        ApiSession(string baseUrl)
        {
            _baseUri = new Uri(baseUrl);
            _http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies, AllowAutoRedirect = false }) { BaseAddress = _baseUri, Timeout = TimeSpan.FromSeconds(60) };
        }

        /// <summary>ログインした API の呼び出し口を作る (antiforgery のトークンはログインの後に取り直す。トークンはユーザーに結び付くので)。</summary>
        public static async Task<ApiSession> LoginAsync(string baseUrl, string userName, string password)
        {
            var session = new ApiSession(baseUrl);
            try
            {
                await session.RefreshAntiforgeryAsync();
                using (var response = await session.PostAsync("api/account/login", new { id = userName, password }))
                {
                    if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Login failed ({(int)response.StatusCode}).");
                }
                await session.RefreshAntiforgeryAsync();
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        async Task RefreshAntiforgeryAsync()
        {
            using var response = await _http.GetAsync("api/account/antiforgery");
            response.EnsureSuccessStatusCode();
        }

        async Task<HttpResponseMessage> PostAsync(string path, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            var token = _cookies.GetCookies(_baseUri)[AntiforgeryName]?.Value;
            if (token != null) request.Headers.Add(AntiforgeryName, token);
            return await _http.SendAsync(request);
        }

        /// <summary>弥生販売のファイルの取込 (取込の画面の「取込」と同じ API)。応答の (成功したか, 文言)。</summary>
        public async Task<(bool IsSucceeded, string Message)> ImportAsync(string id)
        {
            using var response = await PostAsync("api/yayoi/hanbai/import", new { id });
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"The import API failed ({(int)response.StatusCode}): {text}");
            using var json = JsonDocument.Parse(text);
            return (json.RootElement.GetProperty("isSucceeded").GetBoolean(), json.RootElement.GetProperty("message").GetString() ?? string.Empty);
        }

        public void Dispose() => _http.Dispose();
    }
}
