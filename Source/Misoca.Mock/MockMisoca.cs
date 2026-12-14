using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Misoca.Mock
{
    /// <summary>
    /// Misoca API v3 のモック (データはプロセスの中だけ)。公開の Swagger (https://app.misoca.jp/api/v3/swagger_doc) と v3 の共通仕様 (ページは Link ヘッダー) の読みで作ったもので、実物の代わりではない。
    /// 受け付けるもの: OAuth (/oauth2/authorize・/oauth2/token の authorization_code と refresh_token)、/api/v3 の user/me・各一覧 (page・per_page・Link)・1 件・作成 (POST)・PDF・
    /// 状態の操作 (請求書の trashed・submitted・paid、取引先・送り先の trashed の PUT / DELETE)。
    /// 資料から決まらない挙動は <see cref="Behavior"/> で切り替え、障害は <see cref="EnqueueFault"/> で次の要求に起こす。
    /// </summary>
    public sealed class MockMisoca
    {
        public const string ApiPath = "/api/v3";

        static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        //モックの時刻の書き方 (実物の書き方は確かめていない。時差つきの ISO 8601 にしてある)
        static readonly TimeSpan Jst = TimeSpan.FromHours(9);

        readonly object _lock = new();
        readonly Dictionary<string, List<JsonObject>> _tables = new(StringComparer.Ordinal);
        readonly Dictionary<string, (string Scope, DateTimeOffset? ExpiresAt)> _accessTokens = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> _refreshTokens = new(StringComparer.Ordinal);
        readonly Dictionary<string, (string ClientId, string RedirectUri, string Scope)> _codes = new(StringComparer.Ordinal);
        //別のユーザー (アカウント) で認可したコード・トークン (無ければ UserId のユーザー)。GET /user/me はトークンのユーザーを返す
        readonly Dictionary<string, long> _otherUsers = new(StringComparer.Ordinal);
        readonly List<(string ClientId, string ClientSecret)> _clients = new();
        readonly List<MockFault> _faults = new();
        readonly List<MockRecordedRequest> _requests = new();
        JsonObject _company = new();

        public MockMisocaBehavior Behavior { get; } = new();

        /// <summary>モックの時刻 (トークンの期限)。</summary>
        public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

        /// <summary>認可したユーザー (GET /user/me)。</summary>
        public long UserId { get; private set; } = 10001;
        public string UserEmail { get; private set; } = "user@example.com";

        /// <summary>登録されているアプリケーション (クライアント)。</summary>
        public IReadOnlyList<(string ClientId, string ClientSecret)> Clients => _clients;

        /// <summary>表 (一覧のパス) の名前。</summary>
        public static readonly string[] TableNames = { "contact_groups", "contacts", "dealing_items", "invoices", "estimates", "delivery_slips" };

        static readonly Dictionary<string, string> ItemPaths = new()
        {
            ["contact_group"] = "contact_groups",
            ["contact"] = "contacts",
            ["dealing_item"] = "dealing_items",
            ["invoice"] = "invoices",
            ["estimate"] = "estimates",
            ["delivery_slip"] = "delivery_slips",
        };

        static bool IsDocument(string table) => table is "invoices" or "estimates" or "delivery_slips";

        // ---------------------------------------------------------------- 作る

        public static MockMisoca FromFile(string path) => FromJson(File.ReadAllText(path));

        public static MockMisoca FromJson(string text)
        {
            var root = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("The mock data is not a JSON object.");
            var mock = new MockMisoca();
            if (root["user"] is JsonObject user)
            {
                mock.UserId = user["id"]!.GetValue<long>();
                mock.UserEmail = user["email"]?.GetValue<string>() ?? mock.UserEmail;
            }
            foreach (var client in root["clients"]?.AsArray() ?? new JsonArray())
                mock._clients.Add((client!["client_id"]!.GetValue<string>(), client["client_secret"]!.GetValue<string>()));
            foreach (var token in root["access_tokens"]?.AsArray() ?? new JsonArray())
                mock._accessTokens[token!["token"]!.GetValue<string>()] = (token["scope"]?.GetValue<string>() ?? "write", null);
            foreach (var token in root["refresh_tokens"]?.AsArray() ?? new JsonArray())
                mock._refreshTokens[token!["token"]!.GetValue<string>()] = token["scope"]?.GetValue<string>() ?? "write";
            mock._company = root["company"] as JsonObject ?? new JsonObject();
            //送り先を先に入れる (書類の取引先名を送り先から写す)
            foreach (var table in TableNames)
            {
                mock._tables[table] = new List<JsonObject>();
                foreach (var row in root[table]?.AsArray() ?? new JsonArray()) mock._tables[table].Add(mock.Normalize(table, (JsonObject)row!.DeepClone()));
            }
            return mock;
        }

        // ---------------------------------------------------------------- テストの道具

        /// <summary>表の行 (ID の昇順。コピー)。</summary>
        public List<JsonObject> Rows(string table)
        {
            lock (_lock) return _tables[table].OrderBy(Id).Select(e => (JsonObject)e.DeepClone()).ToList();
        }

        /// <summary>行 1 つ (コピー)。無ければ null。</summary>
        public JsonObject? Row(string table, long id)
        {
            lock (_lock) return (JsonObject?)_tables[table].FirstOrDefault(e => Id(e) == id)?.DeepClone();
        }

        /// <summary>行を足す (足りない項目は埋める)。ID が無ければ採番する。足した行の ID。</summary>
        public long AddRow(string table, JsonObject row)
        {
            lock (_lock)
            {
                if (row["id"] == null) row["id"] = NextId(table);
                _tables[table].Add(Normalize(table, row));
                return Id(row);
            }
        }

        /// <summary>行の項目を書き換える (テストの準備用)。</summary>
        public void SetValue(string table, long id, string name, JsonNode? value)
        {
            lock (_lock) _tables[table].First(e => Id(e) == id)[name] = value;
        }

        /// <summary>受けた要求 (/api/v3 と /oauth2)。</summary>
        public List<MockRecordedRequest> Requests
        {
            get { lock (_lock) return _requests.ToList(); }
        }

        public void ClearRequests()
        {
            lock (_lock) _requests.Clear();
        }

        /// <summary>次の (合う) 要求に障害を起こす。</summary>
        public void EnqueueFault(MockFault fault)
        {
            lock (_lock) _faults.Add(fault);
        }

        /// <summary>認可コードを発行する (/oauth2/authorize で同意したのと同じ)。userId は認可したユーザー (null なら <see cref="UserId"/>)。</summary>
        public string IssueCode(string clientId, string redirectUri, string scope = "write", long? userId = null)
        {
            var code = "code-" + Guid.NewGuid().ToString("N");
            lock (_lock)
            {
                _codes[code] = (clientId, redirectUri, scope);
                if (userId != null) _otherUsers[code] = userId.Value;
            }
            return code;
        }

        /// <summary>アクセストークンを発行する (テストの準備用)。userId はトークンのユーザー (null なら <see cref="UserId"/>)。</summary>
        public string AddAccessToken(string scope = "write", DateTimeOffset? expiresAt = null, long? userId = null)
        {
            var token = "at-" + Guid.NewGuid().ToString("N");
            lock (_lock)
            {
                _accessTokens[token] = (scope, expiresAt);
                if (userId != null) _otherUsers[token] = userId.Value;
            }
            return token;
        }

        /// <summary>リフレッシュトークンを発行する (テストの準備用)。userId はトークンのユーザー (null なら <see cref="UserId"/>)。</summary>
        public string AddRefreshToken(string scope = "write", long? userId = null)
        {
            var token = "rt-" + Guid.NewGuid().ToString("N");
            lock (_lock)
            {
                _refreshTokens[token] = scope;
                if (userId != null) _otherUsers[token] = userId.Value;
            }
            return token;
        }

        /// <summary>今あるアクセストークンを全部無効にする (期限切れ・取り消しと同じ 401 になる)。</summary>
        public void RevokeAccessTokens()
        {
            lock (_lock) _accessTokens.Clear();
        }

        public bool IsAccessTokenValid(string token)
        {
            lock (_lock) return _accessTokens.TryGetValue(token, out var t) && (t.ExpiresAt == null || Now() < t.ExpiresAt);
        }

        public bool IsRefreshTokenValid(string token)
        {
            lock (_lock) return _refreshTokens.ContainsKey(token);
        }

        // ---------------------------------------------------------------- 受ける

        static MockResponse Json(int status, JsonNode? body) => new() { Status = status, Body = body?.ToJsonString(JsonOptions) ?? string.Empty };

        static MockResponse Reasons(int status, params string[] reasons)
            => Json(status, new JsonObject { ["reasons"] = new JsonArray(reasons.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray()) });

        public Task<MockResponse> HandleAsync(MockRequest request)
        {
            MockFault? fault;
            lock (_lock)
            {
                _requests.Add(new MockRecordedRequest(request.Method, request.Path, request.QueryString, request.Body, request.Authorization));
                fault = _faults.FirstOrDefault(e => (e.Method == null || string.Equals(e.Method, request.Method, StringComparison.OrdinalIgnoreCase)) &&
                    (e.PathPrefix == null || request.Path.StartsWith(e.PathPrefix, StringComparison.Ordinal)));
                if (fault != null) _faults.Remove(fault);
            }
            if (fault != null && !fault.AbortAfterProcessing)
            {
                if (fault.Abort) return Task.FromResult(new MockResponse { Abort = true });
                var response = fault.Body != null ? new MockResponse { Status = fault.Status, Body = fault.Body } : Reasons(fault.Status, "mock fault");
                if (fault.RetryAfterSeconds is { } seconds) response.Headers["Retry-After"] = seconds.ToString(CultureInfo.InvariantCulture);
                return Task.FromResult(response);
            }
            MockResponse result;
            lock (_lock) result = Handle(request);
            if (fault != null) return Task.FromResult(new MockResponse { Abort = true });
            return Task.FromResult(result);
        }

        MockResponse Handle(MockRequest request)
        {
            if (request.Path == "/oauth2/authorize" && request.Method == "GET") return Authorize(request);
            if (request.Path == "/oauth2/token" && request.Method == "POST") return Token(request);
            if (!request.Path.StartsWith(ApiPath + "/", StringComparison.Ordinal)) return Reasons(404, "not found");

            //トークン
            var auth = request.Authorization ?? string.Empty;
            var token = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth["Bearer ".Length..] : string.Empty;
            if (!_accessTokens.TryGetValue(token, out var granted) || (granted.ExpiresAt != null && granted.ExpiresAt <= Now()))
            {
                var unauthorized = Json(401, new JsonObject { ["error"] = "invalid_token", ["error_description"] = "The access token is invalid" });
                unauthorized.Headers["WWW-Authenticate"] = "Bearer realm=\"Doorkeeper\", error=\"invalid_token\"";
                return unauthorized;
            }

            var segments = request.Path[(ApiPath.Length + 1)..].Split('/');
            var query = ParseQuery(request.QueryString);
            if (request.Method == "GET")
            {
                if (segments is ["user", "me"])
                {
                    return _otherUsers.TryGetValue(token, out var other)
                        ? Json(200, new JsonObject { ["id"] = other, ["email"] = $"user{other.ToString(CultureInfo.InvariantCulture)}@example.com" })
                        : Json(200, new JsonObject { ["id"] = UserId, ["email"] = UserEmail });
                }
                if (segments.Length == 1 && _tables.ContainsKey(segments[0])) return List(request, segments[0], query);
                if (segments.Length is 2 or 3 && ItemPaths.TryGetValue(segments[0], out var table) &&
                    long.TryParse(segments[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    var row = _tables[table].FirstOrDefault(e => Id(e) == id);
                    if (row == null || (!Behavior.GetByIdReturnsHidden && IsHidden(table, row))) return Reasons(404, "Not Found");
                    if (segments.Length == 2) return Json(200, row);
                    if (segments[2] == "pdf" && IsDocument(table)) return Pdf(table, row);
                }
                return Reasons(404, "Not Found");
            }
            if (request.Method == "POST" && segments.Length == 1 && ItemPaths.TryGetValue(segments[0], out var target))
            {
                if (!granted.Scope.Split(' ').Contains("write")) return Reasons(403, "Forbidden (write scope is required)");
                JsonObject? body = null;
                try { body = JsonNode.Parse(request.Body ?? string.Empty) as JsonObject; }
                catch (JsonException) { }
                if (body == null) return Reasons(400, "The body is not a JSON object");
                return Create(target, body);
            }
            if (request.Method is "PUT" or "DELETE" && segments.Length == 3 && ItemPaths.TryGetValue(segments[0], out var stateTable) &&
                long.TryParse(segments[1], NumberStyles.None, CultureInfo.InvariantCulture, out var stateId) && IsStateOperation(stateTable, segments[2]))
            {
                if (!granted.Scope.Split(' ').Contains("write")) return Reasons(403, "Forbidden (write scope is required)");
                return ChangeState(stateTable, stateId, segments[2], request.Method == "PUT", request.Body);
            }
            return Reasons(404, "Not Found (not implemented in the mock)");
        }

        // ---------------------------------------------------------------- 状態の操作 (Swagger の PUT / DELETE {単数}/{id}/{操作})

        //請求書: trashed (ごみ箱)・submitted (請求済)・paid (入金済)。取引先・送り先: trashed (非表示)。見積書・納品書・品目には無い
        static bool IsStateOperation(string table, string operation) => table switch
        {
            "invoices" => operation is "trashed" or "submitted" or "paid",
            "contact_groups" or "contacts" => operation == "trashed",
            _ => false,
        };

        MockResponse ChangeState(string table, long id, string operation, bool put, string? requestBody)
        {
            var row = _tables[table].FirstOrDefault(e => Id(e) == id);
            if (row == null) return Reasons(404, "Not Found");
            //ごみ箱 (非表示) の行への trashed 以外の操作はモックでは 404 にした (実物の挙動は確かめていない)
            if (operation != "trashed" && IsHidden(table, row)) return Reasons(404, "Not Found");
            var now = Now().ToOffset(Jst).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            switch (operation)
            {
                case "trashed":
                    if (IsDocument(table)) row["trashed_at"] = put ? now : null;
                    else
                    {
                        row["trashed"] = put;
                        row["trashed_at"] = put ? now : null;
                    }
                    break;
                case "submitted":
                    row["invoice_status"] = put ? 1 : 0;
                    break;
                case "paid":
                    if (put)
                    {
                        //本文は必須 (Swagger の body は required。本文なしはモックでは 400 にした)。本文の paid_on (入金日) を省略したらお支払い期限 (Swagger の説明)。
                        //どちらも無いときはモックでは 422 にした (実物は確かめていない)
                        if (string.IsNullOrEmpty(requestBody)) return Reasons(400, "The body is required");
                        JsonObject? body = null;
                        try { body = JsonNode.Parse(requestBody) as JsonObject; }
                        catch (JsonException) { }
                        if (body == null) return Reasons(400, "The body is not a JSON object");
                        var paidOn = body["paid_on"]?.DeepClone();
                        paidOn ??= row["payment_due_on"]?.DeepClone();
                        if (IsBlank(paidOn)) return Reasons(422, "入金日を入力してください");
                        row["payment_status"] = 1;
                        row["invoice_payment_history"] = new JsonObject { ["last_paid_on"] = paidOn };
                    }
                    else
                    {
                        row["payment_status"] = 0;
                        row["invoice_payment_history"] = new JsonObject { ["last_paid_on"] = null };
                    }
                    break;
            }
            row["lock_version"] = (long)Number(JsonNode.Parse(row["lock_version"]?.ToJsonString() ?? "0")) + 1;
            row["updated_at"] = now;
            return Json(200, row.DeepClone());
        }

        // ---------------------------------------------------------------- OAuth

        static Dictionary<string, string> ParseQuery(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in text.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                result[Uri.UnescapeDataString(pair[0].Replace('+', ' '))] = pair.Length == 2 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty;
            }
            return result;
        }

        //同意の画面は出さず、すぐに redirect_uri へ code を返す
        MockResponse Authorize(MockRequest request)
        {
            var query = ParseQuery(request.QueryString);
            var clientId = query.GetValueOrDefault("client_id") ?? string.Empty;
            var redirect = query.GetValueOrDefault("redirect_uri") ?? string.Empty;
            if (query.GetValueOrDefault("response_type") != "code" || !_clients.Any(e => e.ClientId == clientId) || !Uri.TryCreate(redirect, UriKind.Absolute, out _))
                return Json(400, new JsonObject { ["error"] = "invalid_request" });
            var scope = query.GetValueOrDefault("scope") ?? "read";
            var code = "code-" + Guid.NewGuid().ToString("N");
            _codes[code] = (clientId, redirect, scope);
            var location = redirect + (redirect.Contains('?') ? "&" : "?") + "code=" + Uri.EscapeDataString(code);
            if (query.TryGetValue("state", out var state)) location += "&state=" + Uri.EscapeDataString(state);
            var response = new MockResponse { Status = 302, Body = string.Empty };
            response.Headers["Location"] = location;
            return response;
        }

        MockResponse Token(MockRequest request)
        {
            var form = ParseQuery(request.Body ?? string.Empty);
            var clientId = form.GetValueOrDefault("client_id");
            var secret = form.GetValueOrDefault("client_secret");
            //クライアントの認証は本文か Basic のどちらでも受ける
            if ((clientId == null || secret == null) && request.Authorization?.StartsWith("Basic ", StringComparison.Ordinal) == true)
            {
                var pair = Encoding.UTF8.GetString(Convert.FromBase64String(request.Authorization["Basic ".Length..])).Split(':', 2);
                clientId = Uri.UnescapeDataString(pair[0]);
                secret = pair.Length == 2 ? Uri.UnescapeDataString(pair[1]) : null;
            }
            if (!_clients.Any(e => e.ClientId == clientId && e.ClientSecret == secret))
                return Json(401, new JsonObject { ["error"] = "invalid_client", ["error_description"] = "Client authentication failed" });

            string scope;
            switch (form.GetValueOrDefault("grant_type"))
            {
                case "authorization_code":
                    {
                        var code = form.GetValueOrDefault("code") ?? string.Empty;
                        if (!_codes.TryGetValue(code, out var issued) || issued.ClientId != clientId || issued.RedirectUri != form.GetValueOrDefault("redirect_uri"))
                            return Json(400, new JsonObject { ["error"] = "invalid_grant", ["error_description"] = "The provided authorization grant is invalid" });
                        _codes.Remove(code);
                        scope = issued.Scope;
                        var refresh = "rt-" + Guid.NewGuid().ToString("N");
                        _refreshTokens[refresh] = scope;
                        var codeUser = _otherUsers.TryGetValue(code, out var u) ? u : (long?)null;
                        if (codeUser != null) _otherUsers[refresh] = codeUser.Value;
                        return Json(200, IssueAccessToken(scope, refresh, codeUser));
                    }
                case "refresh_token":
                    {
                        var refresh = form.GetValueOrDefault("refresh_token") ?? string.Empty;
                        if (!_refreshTokens.TryGetValue(refresh, out var granted))
                            return Json(400, new JsonObject { ["error"] = "invalid_grant", ["error_description"] = "The provided authorization grant is invalid" });
                        scope = granted;
                        var refreshUser = _otherUsers.TryGetValue(refresh, out var r) ? r : (long?)null;
                        string? rotated = null;
                        if (Behavior.RotateRefreshToken)
                        {
                            _refreshTokens.Remove(refresh);
                            rotated = "rt-" + Guid.NewGuid().ToString("N");
                            _refreshTokens[rotated] = scope;
                            if (refreshUser != null) _otherUsers[rotated] = refreshUser.Value;
                        }
                        return Json(200, IssueAccessToken(scope, rotated, refreshUser));
                    }
                default:
                    return Json(400, new JsonObject { ["error"] = "unsupported_grant_type" });
            }
        }

        JsonObject IssueAccessToken(string scope, string? refreshToken, long? userId)
        {
            var token = "at-" + Guid.NewGuid().ToString("N");
            var lifetime = Behavior.AccessTokenLifetimeSeconds;
            _accessTokens[token] = (scope, lifetime <= 0 ? null : Now().AddSeconds(lifetime));
            if (userId != null) _otherUsers[token] = userId.Value;
            var json = new JsonObject { ["access_token"] = token, ["token_type"] = "Bearer", ["scope"] = scope, ["created_at"] = Now().ToUnixTimeSeconds() };
            if (0 < lifetime) json["expires_in"] = lifetime;
            if (refreshToken != null) json["refresh_token"] = refreshToken;
            return json;
        }

        // ---------------------------------------------------------------- 一覧

        static long Id(JsonObject row) => row["id"]!.GetValue<long>();

        long NextId(string table) => _tables[table].Count == 0 ? (table switch
        {
            "contact_groups" => 2001,
            "contacts" => 3001,
            "dealing_items" => 4001,
            "invoices" => 5001,
            "estimates" => 6001,
            _ => 7001,
        }) : _tables[table].Max(Id) + 1;

        static bool IsHidden(string table, JsonObject row)
            => IsDocument(table) ? row["trashed_at"] != null : row["trashed"] is JsonValue v && v.GetValue<bool>();

        MockResponse List(MockRequest request, string table, Dictionary<string, string> query)
        {
            IEnumerable<JsonObject> rows = _tables[table];
            if (IsDocument(table))
            {
                var type = query.GetValueOrDefault("type") ?? "active";
                rows = type switch
                {
                    "archived" => rows.Where(e => e["archived_at"] != null && e["trashed_at"] == null),
                    "trashed" => rows.Where(e => e["trashed_at"] != null),
                    "untrashed" => rows.Where(e => e["trashed_at"] == null),
                    _ => rows.Where(e => e["archived_at"] == null && e["trashed_at"] == null),
                };
                //実物の既定の並び (作成日の降順) に近い順で返す。コネクターは並びに頼らない
                rows = rows.OrderByDescending(Id);
            }
            else
            {
                if (table is "contact_groups" or "contacts")
                {
                    var trashed = query.GetValueOrDefault("trashed") == "true";
                    rows = rows.Where(e => IsHidden(table, e) == trashed);
                }
                if (table == "contacts" && query.TryGetValue("contact_group_id", out var group) && long.TryParse(group, out var groupId))
                    rows = rows.Where(e => e["contact_group_id"] is JsonValue v && v.GetValue<long>() == groupId);
                rows = rows.OrderBy(Id);
            }
            var list = rows.ToList();
            //一覧の要素に明細を入れない応答 (実物が入れるかは確かめていない)
            if (IsDocument(table) && !Behavior.ListIncludesItems)
            {
                list = list.Select(e =>
                {
                    var copy = (JsonObject)e.DeepClone();
                    copy.Remove("items");
                    return copy;
                }).ToList();
            }

            var paginated = table is not ("contact_groups" or "contacts") || Behavior.PaginateContacts;
            if (!paginated) return Json(200, new JsonArray(list.Select(e => (JsonNode)e.DeepClone()).ToArray()));

            var perPage = query.TryGetValue("per_page", out var p) && int.TryParse(p, out var pp) ? Math.Clamp(pp, 1, Behavior.MaxPerPage) : Behavior.DefaultPerPage;
            var page = query.TryGetValue("page", out var g) && int.TryParse(g, out var gg) && 0 < gg ? gg : 1;
            var last = Math.Max(1, (list.Count + perPage - 1) / perPage);
            var response = Json(200, new JsonArray(list.Skip((page - 1) * perPage).Take(perPage).Select(e => (JsonNode)e.DeepClone()).ToArray()));
            var links = new List<string>();
            if (page < last) links.Add($"<{PageUrl(request, query, page + 1, Behavior.NextLinkKeepsQuery)}>; rel=\"next\"");
            links.Add($"<{PageUrl(request, query, last, Behavior.NextLinkKeepsQuery)}>; rel=\"last\"");
            response.Headers["Link"] = string.Join(", ", links);
            return response;
        }

        //keepQuery が false なら、要求のクエリを引き継がず page だけにする (type は既定の active・per_page は既定の件数に戻る)
        static string PageUrl(MockRequest request, Dictionary<string, string> query, int page, bool keepQuery)
        {
            var parts = keepQuery ? query.Where(e => e.Key != "page").Select(e => Uri.EscapeDataString(e.Key) + "=" + Uri.EscapeDataString(e.Value)).ToList() : new List<string>();
            parts.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
            return request.Origin + request.Path + "?" + string.Join("&", parts);
        }

        // ---------------------------------------------------------------- PDF

        static MockResponse Pdf(string table, JsonObject row)
        {
            //中身は作り物 (書類の番号を入れただけの 1 ページ)
            var number = row[table switch { "invoices" => "invoice_number", "estimates" => "estimate_number", _ => "delivery_slip_number" }]?.GetValue<string>() ?? string.Empty;
            var text = "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
                "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\n% mock " + table + " " + Id(row).ToString(CultureInfo.InvariantCulture) + " " + number + "\ntrailer<</Root 1 0 R>>\n%%EOF\n";
            return new MockResponse { Status = 200, ContentType = "application/pdf", BinaryBody = Encoding.ASCII.GetBytes(text) };
        }

        // ---------------------------------------------------------------- 作成

        static readonly Dictionary<string, string[]> PostKeys = new()
        {
            ["contact_groups"] = new[] { "recipient_name", "recipient_title", "recipient_ruby", "tax_option", "mail_settings", "peppol_id", "bank_accounts" },
            ["contacts"] = new[] { "contact_group_id", "recipient_name", "recipient_title", "recipient_ruby", "tax_option", "recipient_code", "recipient_notes", "recipient_mail_address",
                "recipient_mail_address_cc", "recipient_zip_code", "recipient_address1", "recipient_address2", "recipient_name1", "recipient_name2", "recipient_name3", "recipient_name4",
                "recipient_title2", "recipient_tel_no", "recipient_fax_no", "memo" },
            ["dealing_items"] = new[] { "name", "unit_price", "unit_name", "excluding_withholding_tax", "tax_type" },
            ["invoices"] = new[] { "invoice_number", "issue_date", "subject", "payment_due_on", "contact_id", "body", "items" },
            ["estimates"] = new[] { "estimate_number", "issue_date", "expire_date", "subject", "contact_id", "body", "items" },
            ["delivery_slips"] = new[] { "delivery_slip_number", "issue_date", "delivery_date", "subject", "contact_id", "body", "items" },
        };

        MockResponse Create(string table, JsonObject body)
        {
            var row = new JsonObject();
            foreach (var key in PostKeys[table])
            {
                if (body[key] is { } value) row[key] = value.DeepClone();
            }
            var reasons = new List<string>();
            switch (table)
            {
                case "contact_groups":
                    if (IsBlank(row["recipient_name"])) reasons.Add("取引先名を入力してください");
                    break;
                case "contacts":
                    if (row["contact_group_id"] is JsonValue groupValue)
                    {
                        var group = _tables["contact_groups"].FirstOrDefault(e => Id(e) == groupValue.GetValue<long>());
                        if (group == null) reasons.Add("取引先が見つかりません");
                        else
                        {
                            //取引先 ID を指定したときは、取引先の名前・敬称・ふりがな・消費税設定を使う (Swagger の説明)
                            foreach (var key in new[] { "recipient_name", "recipient_title", "recipient_ruby", "tax_option" }) row[key] = group[key]?.DeepClone();
                        }
                    }
                    else if (IsBlank(row["recipient_name"])) reasons.Add("取引先IDか取引先名を指定してください");
                    break;
                case "dealing_items":
                    if (IsBlank(row["name"])) reasons.Add("品番・品名を入力してください");
                    break;
                default:
                    if (IsBlank(row["issue_date"])) reasons.Add("発行日を入力してください");
                    if (row["contact_id"] is not JsonValue contact || !_tables["contacts"].Any(e => Id(e) == contact.GetValue<long>())) reasons.Add("送り先が見つかりません");
                    if (row["items"] is { } items && items is not JsonArray) reasons.Add("明細が配列ではありません");
                    break;
            }
            if (reasons.Count != 0) return Reasons(422, reasons.ToArray());

            row["id"] = NextId(table);
            var now = Now().ToOffset(Jst).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            row["created_at"] = now;
            row["updated_at"] = now;
            //Misoca が決める値は送られても使わない
            row = Normalize(table, row);
            _tables[table].Add(row);
            return Json(201, row.DeepClone());
        }

        static bool IsBlank(JsonNode? node) => node is not JsonValue v || (v.TryGetValue<string>(out var s) && string.IsNullOrWhiteSpace(s));

        // ---------------------------------------------------------------- 行の形を整える

        static readonly string[] ContactGroupKeys = { "id", "user_id", "recipient_name", "recipient_ruby", "recipient_title", "mail_settings", "trashed", "trashed_at", "tax_option",
            "corporate_number", "peppol_id", "lock_version", "created_at", "updated_at", "bank_accounts" };
        static readonly string[] ContactKeys = { "id", "contact_group_id", "user_id", "recipient_code", "recipient_name", "recipient_ruby", "recipient_title", "recipient_notes",
            "recipient_mail_address", "recipient_mail_address_cc", "recipient_tel_no", "recipient_fax_no", "memo", "favorited", "favorited_at", "trashed", "trashed_at",
            "recipient_zip_code", "recipient_address1", "recipient_address2", "recipient_name1", "recipient_name2", "recipient_name3", "recipient_name4", "recipient_title2",
            "tax_option", "corporate_number", "lock_version", "created_at", "updated_at" };
        static readonly string[] DealingItemKeys = { "id", "name", "unit_price", "unit_name", "excluding_withholding_tax", "tax_type", "lock_version", "created_at", "updated_at" };
        static readonly string[] SenderKeys = { "sender_name1", "sender_name2", "sender_name3", "sender_zip_code", "sender_address1", "sender_address2", "sender_address3",
            "sender_tel", "sender_fax", "sender_email", "sender_registration_number" };

        JsonObject Normalize(string table, JsonObject row)
        {
            var created = Now().ToOffset(Jst).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            row["user_id"] ??= UserId;
            row["lock_version"] ??= 0;
            row["created_at"] ??= created;
            row["updated_at"] ??= row["created_at"]!.DeepClone();
            switch (table)
            {
                case "contact_groups":
                    row["trashed"] ??= false;
                    row["tax_option"] ??= "USE_SENDER";
                    row["bank_accounts"] ??= new JsonArray();
                    var subjects = (row["mail_settings"] as JsonObject)?["subjects"] as JsonObject ?? new JsonObject();
                    foreach (var key in new[] { "estimate", "delivery_slip", "invoice", "simplified_invoice" }) subjects[key] ??= null;
                    row["mail_settings"] = new JsonObject { ["subjects"] = subjects.DeepClone() };
                    Fill(row, ContactGroupKeys);
                    break;
                case "contacts":
                    row["favorited"] ??= false;
                    row["trashed"] ??= false;
                    row["tax_option"] ??= "USE_SENDER";
                    Fill(row, ContactKeys);
                    break;
                case "dealing_items":
                    row["excluding_withholding_tax"] ??= false;
                    row["tax_type"] ??= "USE_SENDER";
                    Fill(row, DealingItemKeys);
                    break;
                default:
                    NormalizeDocument(table, row);
                    break;
            }
            return row;
        }

        static void Fill(JsonObject row, string[] keys)
        {
            foreach (var key in keys)
            {
                if (!row.ContainsKey(key)) row[key] = null;
            }
        }

        static decimal Rate(string? taxType) => taxType switch
        {
            "STANDARD_TAX_10" => 0.10m,
            "REDUCED_TAX_8" or "STANDARD_TAX_8" => 0.08m,
            "STANDARD_TAX_5" => 0.05m,
            "REDUCED_TAX_1" => 0.01m,
            _ => 0m,
        };

        static decimal Number(JsonNode? node)
        {
            if (node is not JsonValue v) return 0m;
            if (v.TryGetValue<decimal>(out var d)) return d;
            return v.TryGetValue<string>(out var s) && decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 0m;
        }

        //書類: 明細の金額・合計・消費税 (税別・切り捨てで計算する作り物)・送り先から写す取引先の項目・既定の値
        void NormalizeDocument(string table, JsonObject row)
        {
            var isInvoice = table == "invoices";
            var contact = row["contact_id"] is JsonValue c ? _tables["contacts"].FirstOrDefault(e => Id(e) == c.GetValue<long>()) : null;
            row["recipient_name"] = contact?["recipient_name"]?.DeepClone();
            row["recipient_title"] = contact?["recipient_title"]?.DeepClone();
            row["recipient_notes"] = contact?["recipient_notes"]?.DeepClone();
            row["issued"] ??= false;
            row["archived_at"] ??= null;
            row["trashed_at"] ??= null;
            var (numberKey, statusKey, dateKey) = table switch
            {
                "invoices" => ("invoice_number", "invoice_status", "payment_due_on"),
                "estimates" => ("estimate_number", "estimate_status", "expire_date"),
                _ => ("delivery_slip_number", "delivery_slip_status", "delivery_date"),
            };
            row[numberKey] ??= null;
            row[statusKey] ??= 0;
            row["payment_status"] ??= 0;
            row[dateKey] ??= null;
            row["subject"] ??= null;
            if (isInvoice) row["invoice_payment_history"] ??= new JsonObject { ["last_paid_on"] = null };

            var items = new JsonArray();
            decimal total = 0m, tax = 0m;
            foreach (var source in row["items"] as JsonArray ?? new JsonArray())
            {
                if (source is not JsonObject item) continue;
                var quantity = Number(item["quantity"]);
                var unitPrice = Number(item["unit_price"]);
                var price = quantity * unitPrice;
                var taxType = item["tax_type"]?.GetValue<string>() ?? "STANDARD_TAX_10";
                total += price;
                tax += price * Rate(taxType);
                var result = new JsonObject();
                if (isInvoice) result["transaction_date"] = item["transaction_date"]?.DeepClone();
                result["name"] = item["name"]?.DeepClone();
                result["unit_price"] = unitPrice;
                result["quantity"] = quantity;
                result["price"] = price;
                result["unit_name"] = item["unit_name"]?.DeepClone();
                result["tax_type"] = taxType;
                if (isInvoice) result["excluding_withholding_tax"] = item["excluding_withholding_tax"]?.DeepClone() ?? false;
                items.Add(result);
            }
            row["items"] = items;
            tax = decimal.Floor(tax);

            var given = row["body"] as JsonObject ?? new JsonObject();
            var body = new JsonObject();
            foreach (var key in SenderKeys) body[key] = given[key]?.DeepClone() ?? _company[key]?.DeepClone();
            body["recipient_zip_code"] = contact?["recipient_zip_code"]?.DeepClone();
            body["recipient_address1"] = contact?["recipient_address1"]?.DeepClone();
            body["recipient_address2"] = contact?["recipient_address2"]?.DeepClone();
            body["recipient_name1"] = contact?["recipient_name"]?.DeepClone();
            body["recipient_name2"] = contact?["recipient_notes"]?.DeepClone();
            body["recipient_name3"] = null;
            body["recipient_name4"] = null;
            body["recipient_title"] = contact?["recipient_title"]?.DeepClone();
            body["notes"] = given["notes"]?.DeepClone();
            body["private_sender_memo"] = given["private_sender_memo"]?.DeepClone();
            body["tax_option"] = given["tax_option"]?.DeepClone() ?? "EXCLUDE";
            body["tax_rounding_policy"] = given["tax_rounding_policy"]?.DeepClone() ?? "FLOOR";
            if (isInvoice)
            {
                body["withholding_tax_type"] = given["withholding_tax_type"]?.DeepClone() ?? "None";
                body["amount_of_withholding_tax"] = 0m;
            }
            body["total_amount"] = total;
            body["tax"] = tax;
            body["total_amount_including_tax"] = total + tax;
            if (isInvoice) body["bank_accounts"] = given["bank_accounts"]?.DeepClone() ?? new JsonArray();
            row["body"] = body;
            Fill(row, new[] { "id", "issue_date", "contact_id", "user_id", "lock_version", "created_at", "updated_at" });
        }
    }
}
