using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using System.Security.Cryptography;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>Misoca の認可で求める権限。</summary>
    public enum MisocaScope
    {
        /// <summary>読むだけ (read)。</summary>
        Read,
        /// <summary>読み書き (write。作成に要る)。</summary>
        Write,
    }

    /// <summary>
    /// 最初の認可 (OAuth 2.0 の認可コードフロー) の補助。トークンを更新する使い方 (ClientId・ClientSecret・TokenFile) のデータソースで、トークンのファイルを最初に作る。
    /// 手順 (画面と Controller はホストが持つ):
    /// 1. <see cref="CreateState"/> で state を作ってセッションなどに取っておき、<see cref="CreateAuthorizationUrl"/> の URL へ利用者 (Misoca のアカウントの持ち主) を送る
    /// 2. Misoca から redirect_uri に code と state が返る。state が 1 で取っておいたものと同じことをホストが確かめる
    /// 3. <see cref="ExchangeCodeAsync"/> で code をトークンに換え、TokenFile に書く
    /// 誰に認可の操作をさせるか (管理者だけにするなど) はホストが決める。
    /// </summary>
    public sealed class MisocaAuthorization
    {
        readonly MisocaConnectionSettings _settings;
        readonly HttpClient _http;
        readonly string _baseUri;

        //テストで待ち時間・時刻を差し替える口
        internal Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;
        internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

        /// <param name="settings">トークンを更新する使い方 (ClientId・ClientSecret・TokenFile) の設定。</param>
        public MisocaAuthorization(MisocaConnectionSettings settings)
            : this(settings, null)
        {
        }

        internal MisocaAuthorization(MisocaConnectionSettings settings, HttpMessageHandler? handler)
        {
            settings.Validate();
            if (!settings.UsesTokenFile)
                throw new MisocaException($"Misoca data source '{settings.Name}': the authorization needs ClientId, ClientSecret and TokenFile in the connection string.");
            _settings = settings;
            _baseUri = settings.GetBaseUri();
            _http = MisocaHttpClient.CreateHttp(settings.TimeoutSeconds, handler);
        }

        string Owner => $"Misoca data source '{_settings.Name}'";

        /// <summary>推測できない state (CSRF を防ぐ。認可の URL に入れ、戻ってきた値と比べる)。</summary>
        public static string CreateState() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>
        /// 認可の URL ({BaseUrl}/oauth2/authorize?response_type=code&amp;client_id=...&amp;redirect_uri=...&amp;scope=...&amp;state=...)。
        /// redirectUri は Misoca のアプリケーションの登録のコールバック URL と同じもの。
        /// </summary>
        public string CreateAuthorizationUrl(string redirectUri, string state, MisocaScope scope = MisocaScope.Read)
        {
            CheckRedirectUri(redirectUri);
            if (string.IsNullOrWhiteSpace(state)) throw new MisocaException($"{Owner}: state is required (use MisocaAuthorization.CreateState).");
            return _baseUri + "/oauth2/authorize?response_type=code" +
                "&client_id=" + Uri.EscapeDataString(_settings.ClientId) +
                "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
                "&scope=" + (scope == MisocaScope.Write ? "write" : "read") +
                "&state=" + Uri.EscapeDataString(state);
        }

        /// <summary>
        /// 認可コードをトークンに換え、TokenFile に書く (前のファイルがあれば置き換える)。redirectUri は認可の URL に入れたものと同じもの。
        /// 送り直さない (コードは 1 回しか使えない)。失敗は MisocaException (コード・シークレットは文言に入れない)。
        /// 接続文字列に ExpectedUserId があれば、新しいトークンで GET /user/me を読んで同じ利用者かを確かめてから書く
        /// (違えば書かずに <see cref="MisocaErrorKind.UserMismatch"/>。動いている接続が別のアカウントのトークンを採らないように)。
        /// </summary>
        public async Task ExchangeCodeAsync(string code, string redirectUri)
        {
            CheckRedirectUri(redirectUri);
            if (string.IsNullOrWhiteSpace(code)) throw new MisocaException($"{Owner}: the authorization code is empty.", MisocaErrorKind.InvalidRequest);
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["client_id"] = _settings.ClientId,
                ["client_secret"] = _settings.ClientSecret,
            };
            var gate = MisocaTokenFile.GetLock(_settings.TokenFile);
            await gate.WaitAsync();
            try
            {
                var token = await MisocaTokenEndpoint.RequestAsync(_http, _baseUri + "/oauth2/token", form, null, () => Now(), e => Delay(e), Owner);
                if (!string.IsNullOrEmpty(_settings.ExpectedUserId)) await CheckUserAsync(token.AccessToken);
                MisocaTokenFile.Write(_settings.TokenFile, token, Owner);
            }
            finally
            {
                gate.Release();
            }
        }

        //新しいトークンの利用者が ExpectedUserId か (GET /user/me を 1 回。送り直さない。違う・確かめられなければ例外で、トークンのファイルは書かない)
        async Task CheckUserAsync(string accessToken)
        {
            const string NotWritten = " The token file was not written.";
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, _baseUri + "/api/v3/user/me");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.Accept.ParseAdd("application/json");
                response = await _http.SendAsync(request);
            }
            catch (Exception e) when (MisocaHttpClient.IsTransport(e))
            {
                throw new MisocaException($"{Owner}: could not reach Misoca to check the authorized user against ExpectedUserId." + NotWritten, MisocaErrorKind.ServiceUnavailable, e);
            }
            using (response)
            {
                var status = (int)response.StatusCode;
                if (!response.IsSuccessStatusCode)
                {
                    var kind = status switch
                    {
                        401 => MisocaErrorKind.Authentication,
                        403 => MisocaErrorKind.Forbidden,
                        _ when 500 <= status || status == 429 => MisocaErrorKind.ServiceUnavailable,
                        _ => MisocaErrorKind.Unknown,
                    };
                    throw new MisocaException($"{Owner}: GET /user/me failed (HTTP {status.ToString(System.Globalization.CultureInfo.InvariantCulture)}), so the authorized user could not be checked against ExpectedUserId." + NotWritten, kind, response.StatusCode);
                }
                string? id;
                try
                {
                    using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    id = MisocaHttpClient.ReadUserId(json);
                }
                catch (Exception e) when (e is System.Text.Json.JsonException || MisocaHttpClient.IsTransport(e))
                {
                    id = null;
                }
                if (id == null)
                    throw new MisocaException($"{Owner}: the response of GET /user/me has no id, so the authorized user could not be checked against ExpectedUserId." + NotWritten, MisocaErrorKind.Unknown, response.StatusCode);
                if (id != _settings.ExpectedUserId)
                    throw new MisocaException($"{Owner}: the authorized Misoca user is not the user of ExpectedUserId. Authorize with the Misoca account of ExpectedUserId." + NotWritten, MisocaErrorKind.UserMismatch);
            }
        }

        void CheckRedirectUri(string redirectUri)
        {
            if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new MisocaException($"{Owner}: redirectUri must be an absolute http(s) URL (the callback URL registered for the application in Misoca).");
        }
    }
}
