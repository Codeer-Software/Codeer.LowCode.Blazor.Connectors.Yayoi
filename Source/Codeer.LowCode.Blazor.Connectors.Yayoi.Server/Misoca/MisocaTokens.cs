using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca
{
    /// <summary>トークンのファイルの中身。</summary>
    sealed class MisocaTokenData
    {
        public string AccessToken { get; init; } = string.Empty;
        public string RefreshToken { get; init; } = string.Empty;
        /// <summary>アクセストークンの期限 (UTC)。分からなければ null (401 を受けるまで使う)。</summary>
        public DateTimeOffset? ExpiresAt { get; init; }
        public string Scope { get; init; } = string.Empty;
        public string TokenType { get; init; } = string.Empty;
    }

    /// <summary>
    /// トークンのファイル (JSON: access_token・refresh_token・expires_at・scope・token_type)。
    /// 書き込みは同じフォルダの一時ファイルに書いてから置き換える (書きかけのファイルを読ませない)。同じファイルの更新はこのプロセスの中で直列にする (<see cref="GetLock"/>)。
    /// </summary>
    static class MisocaTokenFile
    {
        static readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

        static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        /// <summary>ファイルごとの鍵 (読んで・更新して・書き戻すまでを 1 つにする)。</summary>
        internal static SemaphoreSlim GetLock(string path) => _locks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));

        /// <summary>ファイルを読む。無い・読めない・access_token が無ければ MisocaException (パス・中身は文言に入れない)。</summary>
        internal static MisocaTokenData Read(string path, string owner)
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new MisocaException($"{owner}: the token file (TokenFile) does not exist. Authorize the application with MisocaAuthorization first.", MisocaErrorKind.Authentication, e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new MisocaException($"{owner}: the token file (TokenFile) could not be read.", MisocaErrorKind.NotSupported, e);
            }
            try
            {
                var json = JsonNode.Parse(text) as JsonObject;
                string Text(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty;
                var expires = Text("expires_at");
                var data = new MisocaTokenData
                {
                    AccessToken = Text("access_token"),
                    RefreshToken = Text("refresh_token"),
                    ExpiresAt = DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var e) ? e : null,
                    Scope = Text("scope"),
                    TokenType = Text("token_type"),
                };
                if (data.AccessToken.Length == 0) throw new JsonException();
                return data;
            }
            catch (JsonException e)
            {
                throw new MisocaException($"{owner}: the token file (TokenFile) is not a token file of the Misoca connector (no access_token). Authorize the application with MisocaAuthorization again.", MisocaErrorKind.Authentication, e);
            }
        }

        /// <summary>
        /// 一時ファイルを作るときの設定。Windows 以外では所有者だけが読み書きできる権限で作る (既定の権限 (umask) ではほかの利用者が読めることがある)。
        /// Windows ではフォルダの ACL を引き継ぐ (UnixCreateMode は使えない)。
        /// </summary>
        static FileStreamOptions CreateTemporaryFileOptions()
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            return options;
        }

        /// <summary>ファイルに書く (同じフォルダの一時ファイル → 置き換え)。失敗は MisocaException (前のファイルは残る)。</summary>
        internal static void Write(string path, MisocaTokenData data, string owner)
        {
            var json = new JsonObject
            {
                ["access_token"] = data.AccessToken,
                ["refresh_token"] = data.RefreshToken,
                ["expires_at"] = data.ExpiresAt?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["scope"] = data.Scope,
                ["token_type"] = data.TokenType,
            };
            var full = Path.GetFullPath(path);
            var temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                using (var stream = new FileStream(temporary, CreateTemporaryFileOptions()))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json.ToJsonString(JsonOptions));
                }
                File.Move(temporary, full, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temporary); }
                catch (Exception) { /* 一時ファイルが消せなくても元の失敗を伝える */ }
                throw new MisocaException($"{owner}: the token file (TokenFile) could not be written. The renewed token is lost; authorize the application again if Misoca rotated the refresh token.", MisocaErrorKind.NotSupported, e);
            }
        }
    }

    /// <summary>トークンのエンドポイント ({BaseUrl}/oauth2/token) への要求 (認可コードの交換・リフレッシュトークンでの更新)。</summary>
    static class MisocaTokenEndpoint
    {
        const int MaxAttempts = 4;
        static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);

        /// <summary>
        /// 要求して、応答のトークンを返す。previous は更新のとき (応答にリフレッシュトークン・スコープが無ければ前のものを使う)。
        /// やり直すのは「つながる前の失敗」と 429 だけ (送った更新の応答を失ったとき、Misoca がリフレッシュトークンを回していれば前のトークンでは更新できないので、送り直しで状況を変えない)。
        /// </summary>
        internal static async Task<MisocaTokenData> RequestAsync(HttpClient http, string tokenUrl, Dictionary<string, string> form, MisocaTokenData? previous,
            Func<DateTimeOffset> now, Func<TimeSpan, Task> delay, string owner)
        {
            for (var attempt = 1; ; attempt++)
            {
                HttpResponseMessage response;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl) { Content = new FormUrlEncodedContent(form) };
                    request.Headers.Accept.ParseAdd("application/json");
                    response = await http.SendAsync(request);
                }
                catch (Exception e) when (MisocaHttpClient.IsTransport(e))
                {
                    if (MisocaHttpClient.IsNotSent(e) && attempt < MaxAttempts)
                    {
                        await delay(MisocaHttpClient.GetBackoff(attempt));
                        continue;
                    }
                    throw new MisocaException(MisocaHttpClient.IsNotSent(e)
                        ? $"{owner}: could not connect to Misoca to get an access token."
                        : $"{owner}: the token request was sent to Misoca but no response was received. If the token was renewed, the new token is lost; authorize the application again if the next request fails.",
                        MisocaErrorKind.ServiceUnavailable, e);
                }

                using (response)
                {
                    var status = (int)response.StatusCode;
                    if (status == 429 && attempt < MaxAttempts)
                    {
                        var wait = MisocaHttpClient.GetRetryAfter(response) ?? MisocaHttpClient.GetBackoff(attempt);
                        if (wait <= MaxRetryAfter)
                        {
                            await delay(wait);
                            continue;
                        }
                    }
                    string text;
                    try
                    {
                        text = await response.Content.ReadAsStringAsync();
                    }
                    catch (Exception e) when (MisocaHttpClient.IsTransport(e))
                    {
                        throw new MisocaException($"{owner}: the response of the token request of Misoca could not be read.", MisocaErrorKind.ServiceUnavailable, response.StatusCode, e);
                    }
                    JsonObject? json = null;
                    try { json = JsonNode.Parse(text) as JsonObject; }
                    catch (JsonException) { }
                    string Text(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty;

                    if (response.IsSuccessStatusCode && Text("access_token").Length != 0)
                    {
                        DateTimeOffset? expiresAt = null;
                        if (json!["expires_in"] is JsonValue e && (e.TryGetValue<long>(out var seconds) || (e.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out seconds))) && 0 < seconds)
                            expiresAt = now().AddSeconds(seconds);
                        var refresh = Text("refresh_token");
                        var scope = Text("scope");
                        return new MisocaTokenData
                        {
                            AccessToken = Text("access_token"),
                            RefreshToken = refresh.Length != 0 ? refresh : previous?.RefreshToken ?? string.Empty,
                            ExpiresAt = expiresAt,
                            Scope = scope.Length != 0 ? scope : previous?.Scope ?? string.Empty,
                            TokenType = Text("token_type"),
                        };
                    }

                    //OAuth のエラーコード (invalid_grant など) は秘密ではないので文言に入れる。説明は短くする
                    var error = Text("error");
                    var description = Text("error_description");
                    if (200 < description.Length) description = description[..200] + "...";
                    var kind = status == 429 || 500 <= status ? MisocaErrorKind.ServiceUnavailable : MisocaErrorKind.Authentication;
                    var hint = kind == MisocaErrorKind.Authentication ? " Check ClientId and ClientSecret, and authorize the application again if the refresh token is no longer valid." : string.Empty;
                    throw new MisocaException($"{owner}: Misoca did not issue an access token" +
                        $"{(description.Length == 0 ? string.Empty : ": " + description)} (HTTP {status.ToString(CultureInfo.InvariantCulture)}{(error.Length == 0 ? string.Empty : ", " + error)}).{hint}",
                        kind, response.StatusCode);
                }
            }
        }
    }

    /// <summary>
    /// 要求に付けるアクセストークンと、その出所の世代。
    /// 世代は「自分の更新以外で得たトークン (ファイルから採った、自分が持っていたものと違うトークン)」に替わるたびに進む。
    /// 自分の更新 (持っていたトークンのリフレッシュ) で得たトークンは同じ世代 (同じ認可から続くトークン)。
    /// </summary>
    readonly record struct MisocaAccessToken(string Value, long Generation);

    /// <summary>アクセストークンの出所。</summary>
    abstract class MisocaTokenSource
    {
        /// <summary>送る要求に付けるアクセストークン (と世代)。</summary>
        internal abstract Task<MisocaAccessToken> GetTokenAsync();

        /// <summary>rejected が 401 で断られたあと、新しいトークンにする。できたら true (要求を 1 回だけ送り直す)、できなければ false。</summary>
        internal abstract Task<bool> RenewAsync(string rejected);

        /// <summary>401 で断られたときの文言の続き (どうすればよいか)。</summary>
        internal abstract string UnauthorizedHint { get; }
    }

    /// <summary>接続文字列の AccessToken をそのまま使う (更新しない。世代は変わらない)。</summary>
    sealed class StaticTokenSource : MisocaTokenSource
    {
        readonly string _token;

        public StaticTokenSource(string token) => _token = token;

        internal override Task<MisocaAccessToken> GetTokenAsync() => Task.FromResult(new MisocaAccessToken(_token, 0));

        internal override Task<bool> RenewAsync(string rejected) => Task.FromResult(false);

        internal override string UnauthorizedHint
            => " The AccessToken of the connection string is invalid or expired. Write a new one, or use ClientId, ClientSecret and TokenFile so that the token is renewed.";
    }

    /// <summary>
    /// トークンのファイルを使う。期限の 5 分前を過ぎたら、と 401 で断られたら、リフレッシュトークンで更新してファイルに書き戻す
    /// (応答にリフレッシュトークンがあればそれも書く。無ければ前のものを残す。Misoca がリフレッシュトークンを回すかは実物で確かめていないので、どちらでも動くようにしてある)。
    /// 更新の前にファイルを読み直し、ほかの接続 (同じファイルを使うデータソース) が先に更新していればそのトークンを使う。
    /// ファイルから持っていたものと違うトークンを採ったとき (最初の読み込み・ほかの接続の更新・認可のやり直し・ファイルの差し替え) は世代を進める
    /// (ExpectedUserId の確かめをやり直させる。<see cref="MisocaAccessToken"/>)。
    /// </summary>
    sealed class FileTokenSource : MisocaTokenSource
    {
        static readonly TimeSpan Margin = TimeSpan.FromMinutes(5);

        //持っているトークンと世代 (組で差し替える)
        sealed record Held(MisocaTokenData Data, long Generation);

        readonly MisocaConnectionSettings _settings;
        readonly HttpClient _http;
        readonly string _tokenUrl;
        readonly Func<DateTimeOffset> _now;
        readonly Func<TimeSpan, Task> _delay;
        volatile Held? _current;
        long _generation;

        public FileTokenSource(MisocaConnectionSettings settings, HttpClient http, string tokenUrl, Func<DateTimeOffset> now, Func<TimeSpan, Task> delay)
        {
            _settings = settings;
            _http = http;
            _tokenUrl = tokenUrl;
            _now = now;
            _delay = delay;
        }

        string Owner => $"Misoca data source '{_settings.Name}'";

        bool IsFresh(MisocaTokenData data) => data.ExpiresAt == null || _now() < data.ExpiresAt.Value - Margin;

        internal override async Task<MisocaAccessToken> GetTokenAsync()
        {
            var current = _current;
            if (current != null && IsFresh(current.Data)) return new(current.Data.AccessToken, current.Generation);
            var gate = MisocaTokenFile.GetLock(_settings.TokenFile);
            await gate.WaitAsync();
            try
            {
                var file = MisocaTokenFile.Read(_settings.TokenFile, Owner);
                var held = Adopt(file, IsFresh(file) ? file : await RefreshAsync(file));
                return new(held.Data.AccessToken, held.Generation);
            }
            finally
            {
                gate.Release();
            }
        }

        internal override async Task<bool> RenewAsync(string rejected)
        {
            var gate = MisocaTokenFile.GetLock(_settings.TokenFile);
            await gate.WaitAsync();
            try
            {
                var file = MisocaTokenFile.Read(_settings.TokenFile, Owner);
                //ほかの接続が先に更新していれば、そのトークンで送り直す
                Adopt(file, file.AccessToken != rejected && IsFresh(file) ? file : await RefreshAsync(file));
                return true;
            }
            finally
            {
                gate.Release();
            }
        }

        //file (読んだファイル) から得た token を持つ。file が持っていたトークンと違えば、自分の更新の続きではないので世代を進める (鍵の中で呼ぶ)
        Held Adopt(MisocaTokenData file, MisocaTokenData token)
        {
            var current = _current;
            var generation = current != null && current.Data.AccessToken == file.AccessToken ? current.Generation : ++_generation;
            var held = new Held(token, generation);
            _current = held;
            return held;
        }

        async Task<MisocaTokenData> RefreshAsync(MisocaTokenData file)
        {
            if (file.RefreshToken.Length == 0)
                throw new MisocaException($"{Owner}: the token file (TokenFile) has no refresh token, so the access token cannot be renewed. Authorize the application with MisocaAuthorization again.", MisocaErrorKind.Authentication);
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = file.RefreshToken,
                ["client_id"] = _settings.ClientId,
                ["client_secret"] = _settings.ClientSecret,
            };
            var renewed = await MisocaTokenEndpoint.RequestAsync(_http, _tokenUrl, form, file, _now, _delay, Owner);
            MisocaTokenFile.Write(_settings.TokenFile, renewed, Owner);
            return renewed;
        }

        internal override string UnauthorizedHint
            => " Misoca rejected the renewed access token too. Authorize the application with MisocaAuthorization again.";
    }
}
