using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca
{
    /// <summary>Misoca の API の応答 (成功したもの)。</summary>
    sealed class MisocaResponse : IDisposable
    {
        /// <summary>本文の JSON (本文が無い・JSON でなければ null)。</summary>
        public JsonDocument? Json { get; init; }
        /// <summary>本文のバイト列 (バイト列で求めたとき)。</summary>
        public byte[]? Bytes { get; init; }
        /// <summary>
        /// Link ヘッダーの rel="next" の URL (無ければ null)。ここでは宛先を確かめない
        /// (次ページを自分で組む一覧は「次があるか」の印にだけ使う。この URL をたどるときは <see cref="MisocaHttpClient.SendAsync"/> が API のパスの中かを確かめる)。
        /// </summary>
        public string? NextUrl { get; init; }
        /// <summary>この応答を得た要求に付けたトークンの世代。</summary>
        public long TokenGeneration { get; init; }

        public void Dispose() => Json?.Dispose();
    }

    /// <summary>
    /// Misoca API v3 への送信。トークンの付与と更新・やり直し・エラーの分類・利用者の確かめ (ExpectedUserId) を受け持つ。
    /// 宛先は {BaseUrl}/api/v3/ の中だけ (応答の次ページの URL もここで始まるものだけたどる。トークンをほかの宛先へ送らない)。リダイレクトには従わない。
    /// 読み出しは 429・502 / 503 / 504・通信の失敗を 3 回までやり直す (待ち時間は Retry-After があればそれ)。
    /// 書き込みは送り直さない: 送ったあと応答を受け取れなかった・5xx・3xx は「結果不明」、つながる前の失敗は「送っていない」。
    /// 401 は、トークンを更新できる設定 (TokenFile) なら更新して 1 回だけ送り直す (401 は処理されていないので書き込みでも送り直してよい)。
    /// </summary>
    sealed class MisocaHttpClient
    {
        const int MaxAttempts = 4;
        //待てと言われた時間がこれより長ければ待たずにエラーにする
        static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);

        readonly HttpClient _http;
        readonly MisocaConnectionSettings _settings;
        readonly string _baseUri;
        readonly SemaphoreSlim _userLock = new(1, 1);
        //ExpectedUserId を確かめたトークンの世代 (MisocaAccessToken.Generation。まだなら -1)
        long _checkedGeneration = -1;

        internal MisocaTokenSource Tokens { get; }

        //テストで待ち時間・時刻を差し替える口
        internal Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;
        internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

        internal MisocaHttpClient(MisocaConnectionSettings settings, HttpMessageHandler? handler)
        {
            _settings = settings;
            _baseUri = settings.GetBaseUri();
            _http = CreateHttp(settings.TimeoutSeconds, handler);
            Tokens = settings.UsesTokenFile
                ? new FileTokenSource(settings, _http, TokenUrl, () => Now(), e => Delay(e))
                : new StaticTokenSource(settings.AccessToken);
        }

        /// <summary>リダイレクトに従わない HttpClient。handler はテストで送信を差し替えるとき。</summary>
        internal static HttpClient CreateHttp(int timeoutSeconds, HttpMessageHandler? handler)
        {
            var http = handler == null
                ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
                : new HttpClient(handler, false);
            http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            return http;
        }

        /// <summary>API の根 ({BaseUrl}/api/v3/)。</summary>
        internal string ApiRoot => _baseUri + "/api/v3/";

        /// <summary>トークンのエンドポイント ({BaseUrl}/oauth2/token)。</summary>
        internal string TokenUrl => _baseUri + "/oauth2/token";

        string Owner => $"Misoca data source '{_settings.Name}'";

        // ---------------------------------------------------------------- 分類の道具

        //接続が出来る前の失敗 (名前の解決・接続・TLS・プロキシ)。要求は送られていない。分類の無い例外 (HTTP の送信を差し替えたときなど) は「送られたかもしれない」として扱う
        internal static bool IsNotSent(Exception e)
            => e is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError };

        //通信の失敗・タイムアウト
        internal static bool IsTransport(Exception e) => e is HttpRequestException || e is IOException || e is TaskCanceledException;

        internal static TimeSpan? GetRetryAfter(HttpResponseMessage response)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter?.Delta is { } delta) return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
            if (retryAfter?.Date is { } date)
            {
                var wait = date - DateTimeOffset.UtcNow;
                return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
            }
            return null;
        }

        internal static TimeSpan GetBackoff(int attempt)
            => TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));

        static string Shorten(string text) => text.Length <= 500 ? text : text[..500] + "...";

        // ---------------------------------------------------------------- 宛先

        //API のパスの中か (同じスキーム・ホスト・ポートで、パスが /api/v3/ で始まる)
        bool IsInsideApi(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Uri.TryCreate(ApiRoot, UriKind.Absolute, out var root)) return false;
            return uri.Scheme == root.Scheme && string.Equals(uri.Host, root.Host, StringComparison.OrdinalIgnoreCase) && uri.Port == root.Port &&
                uri.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.Ordinal) && string.IsNullOrEmpty(uri.UserInfo);
        }

        static readonly Regex LinkPattern = new(@"<([^>]*)>((?:\s*;\s*[^;,]+)*)", RegexOptions.CultureInvariant);
        static readonly Regex RelPattern = new(@"(?:^|;)\s*rel\s*=\s*""?([^"";]+)""?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Link ヘッダー (RFC 5988) の rel="next" の URL。無ければ null。</summary>
        internal static string? GetNextLink(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Link", out var values)) return null;
            foreach (Match link in LinkPattern.Matches(string.Join(",", values)))
            {
                var rel = RelPattern.Match(link.Groups[2].Value);
                if (rel.Success && rel.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("next", StringComparer.OrdinalIgnoreCase))
                    return link.Groups[1].Value.Trim();
            }
            return null;
        }

        // ---------------------------------------------------------------- 送信

        /// <summary>
        /// API に送る。url は v3 からの相対パス (invoices など) か、応答の次ページの URL (API のパスの中のものだけ)。
        /// 成功 (2xx) は応答 (JSON か、binary ならバイト列)。失敗は MisocaException。
        /// ExpectedUserId があれば、まだ確かめていない世代のトークン (最初・ファイルから採った別のトークン) で送る前に利用者を確かめる。
        /// </summary>
        internal async Task<MisocaResponse> SendAsync(HttpMethod method, string url, JsonNode? body, bool isRead, bool binary = false)
        {
            var absolute = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : ApiRoot + url;
            if (!IsInsideApi(absolute))
                throw new MisocaException($"{Owner}: Misoca returned a URL outside of the API for the next page. It was not followed.", MisocaErrorKind.Unknown);
            return await SendCoreAsync(method, absolute, body, isRead, binary, true);
        }

        //このトークンの世代で、まだ ExpectedUserId を確かめていないか
        bool NeedsUserCheck(long generation) => !string.IsNullOrEmpty(_settings.ExpectedUserId) && Interlocked.Read(ref _checkedGeneration) != generation;

        //認可した利用者が ExpectedUserId か (確かめるまで何も送らない。合っていたら、確かめたトークンの世代を覚える)
        async Task EnsureUserAsync(long generation)
        {
            await _userLock.WaitAsync();
            try
            {
                if (!NeedsUserCheck(generation)) return;
                using var response = await SendCoreAsync(HttpMethod.Get, ApiRoot + "user/me", null, true, false, false);
                if (ReadUserId(response.Json) is not { } id)
                    throw new MisocaException($"{Owner}: the response of GET /user/me has no id, so the user could not be checked against ExpectedUserId. Nothing else was sent.", MisocaErrorKind.Unknown);
                if (id != _settings.ExpectedUserId)
                    throw new MisocaException($"{Owner}: the authorized Misoca user is not the user of ExpectedUserId. Check the token (or the token file) and ExpectedUserId. Nothing else was sent.", MisocaErrorKind.UserMismatch);
                Interlocked.Exchange(ref _checkedGeneration, response.TokenGeneration);
            }
            finally
            {
                _userLock.Release();
            }
        }

        /// <summary>GET /user/me の応答の id (数か文字)。無ければ null。</summary>
        internal static string? ReadUserId(JsonDocument? json)
        {
            if (json?.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("id", out var element)) return null;
            return element.ValueKind == JsonValueKind.Number ? element.GetRawText() : element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        }

        async Task<MisocaResponse> SendCoreAsync(HttpMethod method, string absolute, JsonNode? body, bool isRead, bool binary, bool checkUser)
        {
            var bytes = body == null ? null : Encoding.UTF8.GetBytes(body.ToJsonString());
            var tokenRenewed = false;
            var userChecks = 0;
            for (var attempt = 1; ; attempt++)
            {
                var (token, generation) = await Tokens.GetTokenAsync();
                //まだ確かめていない世代のトークンでは、確かめてから取り直す (確かめる間にトークンが替わることがあるので、何度も替わり続けたら止める)
                if (checkUser && NeedsUserCheck(generation))
                {
                    if (3 <= userChecks++)
                        throw new MisocaException($"{Owner}: the access token kept changing while the user was checked against ExpectedUserId. Nothing else was sent.", MisocaErrorKind.Unknown);
                    await EnsureUserAsync(generation);
                    attempt--;
                    continue;
                }
                HttpResponseMessage response;
                using (var request = new HttpRequestMessage(method, absolute))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    request.Headers.Accept.ParseAdd(binary ? "application/pdf" : "application/json");
                    if (bytes != null)
                    {
                        request.Content = new ByteArrayContent(bytes);
                        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
                    }
                    try
                    {
                        response = await _http.SendAsync(request);
                    }
                    catch (Exception e) when (IsTransport(e))
                    {
                        //書き込みでも、つながる前の失敗なら「結果不明」にしない (送られていない)
                        if (!isRead && IsNotSent(e))
                            throw new MisocaException($"{Owner}: could not connect to Misoca, so nothing was sent.", MisocaErrorKind.ServiceUnavailable, e);
                        if (!isRead)
                            throw new MisocaException($"{Owner}: the request was sent to Misoca but no response was received. Whether it was processed is unknown. Check the data in Misoca before retrying.",
                                MisocaErrorKind.WriteResultUnknown, e);
                        if (attempt < MaxAttempts)
                        {
                            await Delay(GetBackoff(attempt));
                            continue;
                        }
                        throw new MisocaException($"{Owner}: could not reach Misoca (network error or timeout).", MisocaErrorKind.ServiceUnavailable, e);
                    }
                }

                using (response)
                {
                    var status = (int)response.StatusCode;
                    //トークンが期限切れ・取り消し (処理されていない)。更新できる設定なら更新して 1 回だけ送り直す
                    if (status == 401 && !tokenRenewed && await Tokens.RenewAsync(token))
                    {
                        tokenRenewed = true;
                        attempt--;
                        continue;
                    }
                    var isThrottled = status == 429;
                    var isTemporary = response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
                    if (isRead && (isThrottled || isTemporary) && attempt < MaxAttempts)
                    {
                        var wait = GetRetryAfter(response) ?? GetBackoff(attempt);
                        if (wait <= MaxRetryAfter)
                        {
                            await Delay(wait);
                            continue;
                        }
                    }

                    if (response.IsSuccessStatusCode)
                    {
                        var next = GetNextLink(response);
                        if (binary)
                        {
                            try
                            {
                                return new MisocaResponse { Bytes = await response.Content.ReadAsByteArrayAsync(), NextUrl = next, TokenGeneration = generation };
                            }
                            catch (Exception e) when (IsTransport(e))
                            {
                                throw new MisocaException($"{Owner}: the response of Misoca could not be read.", MisocaErrorKind.ServiceUnavailable, response.StatusCode, e);
                            }
                        }
                        var success = await ReadTextAsync(response);
                        if (success == null)
                        {
                            throw isRead
                                ? new MisocaException($"{Owner}: the response of Misoca could not be read.", MisocaErrorKind.ServiceUnavailable, response.StatusCode)
                                : new MisocaException($"{Owner}: the response of Misoca could not be read. Whether the write was processed is unknown. Check the data in Misoca before retrying.", MisocaErrorKind.WriteResultUnknown, response.StatusCode);
                        }
                        return new MisocaResponse { Json = TryParse(success), NextUrl = next, TokenGeneration = generation };
                    }

                    var text = await ReadTextAsync(response) ?? string.Empty;
                    var kind = status switch
                    {
                        401 => MisocaErrorKind.Authentication,
                        403 => MisocaErrorKind.Forbidden,
                        404 => MisocaErrorKind.NotFound,
                        409 => MisocaErrorKind.Conflict,
                        429 => MisocaErrorKind.ServiceUnavailable,
                        _ when 500 <= status => isRead ? MisocaErrorKind.ServiceUnavailable : MisocaErrorKind.WriteResultUnknown,
                        _ when 400 <= status => MisocaErrorKind.InvalidRequest,
                        _ when 300 <= status => isRead ? MisocaErrorKind.Unknown : MisocaErrorKind.WriteResultUnknown,
                        _ => MisocaErrorKind.Unknown,
                    };
                    var detail = new StringBuilder(Owner).Append(": ");
                    var reasons = GetReasons(text);
                    detail.Append(string.IsNullOrEmpty(reasons) ? "Misoca returned an error" : Shorten(reasons));
                    detail.Append(" (HTTP ").Append(status.ToString(CultureInfo.InvariantCulture)).Append(").");
                    if (status == 401) detail.Append(Tokens.UnauthorizedHint);
                    if (status == 403) detail.Append(" Check the scope of the authorization (write is required to create).");
                    if (kind == MisocaErrorKind.WriteResultUnknown) detail.Append(" Whether the write was processed is unknown. Check the data in Misoca before retrying.");
                    if (300 <= status && status < 400) detail.Append(" Redirects are not followed.");
                    throw new MisocaException(detail.ToString(), kind, response.StatusCode);
                }
            }
        }

        static async Task<string?> ReadTextAsync(HttpResponseMessage response)
        {
            try
            {
                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception e) when (IsTransport(e))
            {
                return null;
            }
        }

        static JsonDocument? TryParse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        //エラーの本文の理由 (ApiEntity_Error の reasons。OAuth の形 (error・error_description) と message も読む)
        static string? GetReasons(string text)
        {
            using var json = TryParse(text);
            if (json == null || json.RootElement.ValueKind != JsonValueKind.Object) return null;
            var root = json.RootElement;
            if (root.TryGetProperty("reasons", out var reasons) && reasons.ValueKind == JsonValueKind.Array)
            {
                var list = reasons.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                if (list.Count != 0) return string.Join("; ", list);
            }
            if (root.TryGetProperty("error_description", out var description) && description.ValueKind == JsonValueKind.String) return description.GetString();
            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String) return message.GetString();
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String) return error.GetString();
            return null;
        }
    }
}
