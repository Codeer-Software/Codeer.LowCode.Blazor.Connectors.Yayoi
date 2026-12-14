using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Misoca.Mock;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>
    /// トークンのファイルを使う設定 (ClientId・ClientSecret・TokenFile) と最初の認可 (MisocaAuthorization)。
    /// Misoca がリフレッシュトークンを回すかは資料から決まらないので、モックの両側 (回す・回さない) で同じに動くことを確かめる。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class TokenFileTest
    {
        const string ClientId = "mock-client-id";
        const string ClientSecret = "mock-client-secret";
        const string Redirect = "https://app.example.test/misoca/callback";

        MockHarness _h = null!;
        string _directory = null!;
        string _file = null!;
        DateTimeOffset _now = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        [SetUp]
        public async Task SetUp()
        {
            _h = await MockHarness.StartAsync(editMock: e => e.Now = () => _now);
            _directory = Path.Combine(Path.GetTempPath(), "misoca-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _file = Path.Combine(_directory, "token.json");
        }

        [TearDown]
        public async Task TearDown()
        {
            await _h.DisposeAsync();
            Directory.Delete(_directory, true);
        }

        MisocaConnectionSettings Settings(string file) => MockHarness.CreateSettings($"ClientId={ClientId};ClientSecret={ClientSecret};TokenFile={file}");

        MisocaConnection Connect() => _h.CreateConnection(Settings(_file));

        JsonObject File() => JsonNode.Parse(System.IO.File.ReadAllText(_file))!.AsObject();

        void WriteFile(string accessToken, string refreshToken, DateTimeOffset? expiresAt)
            => System.IO.File.WriteAllText(_file, new JsonObject
            {
                ["access_token"] = accessToken,
                ["refresh_token"] = refreshToken,
                ["expires_at"] = expiresAt?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                ["scope"] = "write",
                ["token_type"] = "Bearer",
            }.ToJsonString());

        static MisocaTableDefinition Invoices => MisocaSchema.Find(MisocaTables.Invoices)!;

        List<MockRecordedRequest> TokenRequests => _h.Mock.Requests.Where(e => e.Path == "/oauth2/token").ToList();

        // ---------------------------------------------------------------- 最初の認可

        [Test]
        public void 認可のURL()
        {
            var url = new Uri(_h.CreateAuthorization(Settings(_file)).CreateAuthorizationUrl(Redirect, "state-1", MisocaScope.Write));
            Assert.That(url.GetLeftPart(UriPartial.Path), Is.EqualTo(MockHarness.Host + "/oauth2/authorize"));
            var query = System.Web.HttpUtility.ParseQueryString(url.Query);
            Assert.That(query["response_type"], Is.EqualTo("code"));
            Assert.That(query["client_id"], Is.EqualTo(ClientId));
            Assert.That(query["redirect_uri"], Is.EqualTo(Redirect));
            Assert.That(query["scope"], Is.EqualTo("write"));
            Assert.That(query["state"], Is.EqualTo("state-1"));
            Assert.That(url.Query, Does.Not.Contain(ClientSecret));

            var state = MisocaAuthorization.CreateState();
            Assert.That(state, Has.Length.GreaterThanOrEqualTo(40).And.Not.EqualTo(MisocaAuthorization.CreateState()));
            Assert.Throws<MisocaException>(() => _h.CreateAuthorization(Settings(_file)).CreateAuthorizationUrl("/relative", "s"));
            Assert.Throws<MisocaException>(() => _h.CreateAuthorization(MockHarness.CreateSettings("AccessToken=x")));
        }

        [Test]
        public async Task コードを交換してファイルに書きそのトークンで読める()
        {
            var code = _h.Mock.IssueCode(ClientId, Redirect);
            await _h.CreateAuthorization(Settings(_file)).ExchangeCodeAsync(code, Redirect);

            var file = File();
            Assert.That(_h.Mock.IsAccessTokenValid(file["access_token"]!.GetValue<string>()), Is.True);
            Assert.That(_h.Mock.IsRefreshTokenValid(file["refresh_token"]!.GetValue<string>()), Is.True);
            Assert.That(file["expires_at"]!.GetValue<string>(), Is.EqualTo("2026-06-02T00:00:00Z"));
            Assert.That(Directory.GetFiles(_directory), Has.Length.EqualTo(1), "一時ファイルが残っていない");

            var rows = await Connect().ReadRowsAsync(Invoices, new AllRows(), 100);
            Assert.That(rows, Is.Not.Empty);
            Assert.That(TokenRequests, Has.Count.EqualTo(1));

            //コードは 1 回しか使えない。送り直さない
            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.CreateAuthorization(Settings(_file)).ExchangeCodeAsync(code, Redirect))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(ex.Message, Does.Contain("invalid_grant").And.Not.Contain(code).And.Not.Contain(ClientSecret));
            Assert.That(TokenRequests, Has.Count.EqualTo(2));
        }

        [Test]
        public void シークレットが違えば認証の失敗()
        {
            var code = _h.Mock.IssueCode(ClientId, Redirect);
            var settings = MockHarness.CreateSettings($"ClientId={ClientId};ClientSecret=wrong-secret;TokenFile={_file}");
            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.CreateAuthorization(settings).ExchangeCodeAsync(code, Redirect))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(System.IO.File.Exists(_file), Is.False);
        }

        // ---------------------------------------------------------------- 更新

        [TestCase(true)]
        [TestCase(false)]
        public async Task 期限の前に更新してファイルに書き戻す(bool rotate)
        {
            _h.Mock.Behavior.RotateRefreshToken = rotate;
            var refresh = _h.Mock.AddRefreshToken();
            WriteFile(_h.Mock.AddAccessToken(expiresAt: _now.AddMinutes(3)), refresh, _now.AddMinutes(3));

            var connection = Connect();
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);

            var file = File();
            Assert.That(TokenRequests, Has.Count.EqualTo(1));
            Assert.That(_h.Mock.IsAccessTokenValid(file["access_token"]!.GetValue<string>()), Is.True);
            Assert.That(file["refresh_token"]!.GetValue<string>(), rotate ? Is.Not.EqualTo(refresh) : Is.EqualTo(refresh));
            Assert.That(_h.Mock.IsRefreshTokenValid(file["refresh_token"]!.GetValue<string>()), Is.True);

            //期限までは同じトークンを使う
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);
            Assert.That(TokenRequests, Has.Count.EqualTo(1));

            //次の期限を過ぎたらもう一度更新する (回さない場合も前のリフレッシュトークンで更新できる)
            _now = _now.AddDays(2);
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);
            Assert.That(TokenRequests, Has.Count.EqualTo(2));
            Assert.That(_h.Mock.IsAccessTokenValid(File()["access_token"]!.GetValue<string>()), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 期限が分からないトークンは401で更新して1回だけ送り直す(bool rotate)
        {
            _h.Mock.Behavior.RotateRefreshToken = rotate;
            _h.Mock.Behavior.AccessTokenLifetimeSeconds = 0;
            WriteFile(_h.Mock.AddAccessToken(), _h.Mock.AddRefreshToken(), null);
            var connection = Connect();
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);
            Assert.That(TokenRequests, Is.Empty);

            //取り消された (期限切れと同じ 401)
            _h.Mock.RevokeAccessTokens();
            _h.Mock.ClearRequests();
            var rows = await connection.ReadRowsAsync(Invoices, new AllRows(), 100);

            Assert.That(rows, Is.Not.Empty);
            Assert.That(_h.Mock.Requests.Select(e => e.Path), Is.EqualTo(new[] { "/api/v3/invoices", "/oauth2/token", "/api/v3/invoices" }));
            Assert.That(File()["expires_at"], Is.Null);
        }

        [Test]
        public async Task 書き込みも401なら更新して1回だけ送り直す()
        {
            WriteFile(_h.Mock.AddAccessToken(), _h.Mock.AddRefreshToken(), null);
            var connection = Connect();
            _h.Mock.RevokeAccessTokens();

            var id = await connection.CreateAsync(MisocaSchema.Find(MisocaTables.ContactGroups)!, new JsonObject { ["recipient_name"] = "更新のあとの作成" });

            Assert.That(_h.Mock.Row("contact_groups", id)!.Text("recipient_name"), Is.EqualTo("更新のあとの作成"));
            Assert.That(_h.Mock.Requests.Count(e => e.Method == "POST" && e.Path == "/api/v3/contact_group"), Is.EqualTo(2));
            Assert.That(_h.Mock.Rows("contact_groups").Count(e => e.Text("recipient_name") == "更新のあとの作成"), Is.EqualTo(1));
        }

        [Test]
        public void 更新したトークンも断られたら再認可を促す()
        {
            WriteFile(_h.Mock.AddAccessToken(), _h.Mock.AddRefreshToken(), null);
            _h.Mock.RevokeAccessTokens();
            _h.Mock.EnqueueFault(new MockFault { Method = "GET", PathPrefix = "/api/v3/invoices", Status = 401 });
            _h.Mock.EnqueueFault(new MockFault { Method = "GET", PathPrefix = "/api/v3/invoices", Status = 401 });

            var ex = Assert.ThrowsAsync<MisocaException>(() => Connect().ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(ex.Message, Does.Contain("Authorize the application with MisocaAuthorization again"));
            Assert.That(TokenRequests, Has.Count.EqualTo(1));
        }

        [Test]
        public void リフレッシュトークンが無効なら再認可を促す()
        {
            WriteFile("expired", "unknown-refresh-token", _now.AddMinutes(-1));
            var ex = Assert.ThrowsAsync<MisocaException>(() => Connect().ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(ex.Message, Does.Contain("invalid_grant").And.Contain("authorize the application again").And.Not.Contain("unknown-refresh-token"));
            Assert.That(File()["refresh_token"]!.GetValue<string>(), Is.EqualTo("unknown-refresh-token"), "失敗したらファイルは変えない");
        }

        [Test]
        public void ファイルが無い壊れているときの文言にパスを出さない()
        {
            var ex = Assert.ThrowsAsync<MisocaException>(() => Connect().ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(ex.Message, Does.Contain("does not exist").And.Not.Contain(_directory));

            System.IO.File.WriteAllText(_file, "{ broken");
            ex = Assert.ThrowsAsync<MisocaException>(() => Connect().ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Message, Does.Contain("not a token file").And.Not.Contain(_directory));
        }

        [Test]
        public void 更新の要求は送れなかったときと429だけやり直す()
        {
            WriteFile("expired", _h.Mock.AddRefreshToken(), _now.AddMinutes(-1));
            _h.Mock.EnqueueFault(new MockFault { PathPrefix = "/oauth2/token", Status = 429, RetryAfterSeconds = 1 });
            _h.Mock.EnqueueFault(new MockFault { PathPrefix = "/oauth2/token", AbortAfterProcessing = true });

            //1 回目は 429 → やり直し。2 回目は処理されたあとで切れた → やり直さない (回っていれば前のリフレッシュトークンは使えない)
            var ex = Assert.ThrowsAsync<MisocaException>(() => Connect().ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.ServiceUnavailable));
            Assert.That(ex.Message, Does.Contain("no response was received"));
            Assert.That(TokenRequests, Has.Count.EqualTo(2));
        }

        // ---------------------------------------------------------------- ExpectedUserId とトークンの差し替え

        const long OtherUser = 20002;

        MisocaConnectionSettings SettingsWithUser(string file)
            => MockHarness.CreateSettings($"ClientId={ClientId};ClientSecret={ClientSecret};TokenFile={file};ExpectedUserId={_h.Mock.UserId}");

        List<string> Paths => _h.Mock.Requests.Select(e => e.Path).ToList();

        int UserMeRequests => _h.Mock.Requests.Count(e => e.Path == "/api/v3/user/me");

        [Test]
        public async Task 認可のやり直しが別のアカウントならトークンのファイルを書かない()
        {
            var settings = SettingsWithUser(_file);
            await _h.CreateAuthorization(settings).ExchangeCodeAsync(_h.Mock.IssueCode(ClientId, Redirect), Redirect);
            Assert.That(UserMeRequests, Is.EqualTo(1), "書く前に新しいトークンで確かめる");
            var before = System.IO.File.ReadAllText(_file);

            var other = _h.Mock.IssueCode(ClientId, Redirect, userId: OtherUser);
            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.CreateAuthorization(settings).ExchangeCodeAsync(other, Redirect))!;

            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.UserMismatch));
            Assert.That(ex.Message, Does.Contain("not written").And.Not.Contain(OtherUser.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(System.IO.File.ReadAllText(_file), Is.EqualTo(before), "前のファイルのまま");
            Assert.That(Directory.GetFiles(_directory), Has.Length.EqualTo(1), "一時ファイルが残っていない");
        }

        [Test]
        public async Task 期限でファイルから別のアカウントのトークンを採ったら確かめ直して何も読まない()
        {
            WriteFile(_h.Mock.AddAccessToken(expiresAt: _now.AddHours(1)), _h.Mock.AddRefreshToken(), _now.AddHours(1));
            var connection = _h.CreateConnection(SettingsWithUser(_file));
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);
            Assert.That(UserMeRequests, Is.EqualTo(1));

            //動いている間に、ファイルが別のアカウントのトークンに替わった (認可のやり直し・手での差し替え)。持っているトークンの期限が近づくとファイルを読み直す
            WriteFile(_h.Mock.AddAccessToken(userId: OtherUser), _h.Mock.AddRefreshToken(userId: OtherUser), _now.AddDays(1));
            _now = _now.AddMinutes(56);
            _h.Mock.ClearRequests();

            var ex = Assert.ThrowsAsync<MisocaException>(() => connection.ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.UserMismatch));
            Assert.That(Paths, Is.EqualTo(new[] { "/api/v3/user/me" }), "確かめるまで何も読まない");
        }

        [Test]
        public async Task 断られたあとファイルから別のアカウントのトークンを採ったら確かめ直す()
        {
            WriteFile(_h.Mock.AddAccessToken(), _h.Mock.AddRefreshToken(), null);
            var connection = _h.CreateConnection(SettingsWithUser(_file));
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);

            //持っているトークンが取り消され、ファイルは別のアカウントのトークンになっている
            _h.Mock.RevokeAccessTokens();
            WriteFile(_h.Mock.AddAccessToken(userId: OtherUser), _h.Mock.AddRefreshToken(userId: OtherUser), null);
            _h.Mock.ClearRequests();

            var ex = Assert.ThrowsAsync<MisocaException>(() => connection.ReadRowsAsync(Invoices, new AllRows(), 100))!;
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.UserMismatch));
            Assert.That(Paths, Is.EqualTo(new[] { "/api/v3/invoices", "/api/v3/user/me" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 自分の更新で得たトークンは確かめ直さない(bool rotate)
        {
            _h.Mock.Behavior.RotateRefreshToken = rotate;
            WriteFile(_h.Mock.AddAccessToken(expiresAt: _now.AddMinutes(3)), _h.Mock.AddRefreshToken(), _now.AddMinutes(3));
            var connection = _h.CreateConnection(SettingsWithUser(_file));
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);
            _now = _now.AddDays(2);
            await connection.ReadRowsAsync(Invoices, new AllRows(), 100);

            Assert.That(TokenRequests, Has.Count.EqualTo(2));
            Assert.That(UserMeRequests, Is.EqualTo(1));
        }

        [Test]
        [Platform(Exclude = "Win")]
        public async Task Windows以外ではトークンのファイルを所有者だけが読み書きできる権限で作る()
        {
            await _h.CreateAuthorization(Settings(_file)).ExchangeCodeAsync(_h.Mock.IssueCode(ClientId, Redirect), Redirect);
            if (!OperatingSystem.IsWindows())
                Assert.That(System.IO.File.GetUnixFileMode(_file), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }

        [Test]
        public async Task 同じファイルの更新は直列で2つ目の接続はファイルのトークンを使う()
        {
            _h.Mock.Behavior.RotateRefreshToken = true;
            WriteFile("expired", _h.Mock.AddRefreshToken(), _now.AddMinutes(-1));
            var first = Connect();
            var second = Connect();

            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => (i % 2 == 0 ? first : second).ReadRowsAsync(Invoices, new AllRows(), 100)));

            Assert.That(TokenRequests, Has.Count.EqualTo(1));
            Assert.That(_h.Mock.IsAccessTokenValid(File()["access_token"]!.GetValue<string>()), Is.True);
        }
    }
}
