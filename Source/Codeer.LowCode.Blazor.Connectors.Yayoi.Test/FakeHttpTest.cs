using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using System.Net;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>偽物の HTTP で、要求の形・ページのたどり方・エラーの分類・やり直し・書き込みを送り直さないことを確かめる。</summary>
    [SetUICulture("en-US")]
    public class FakeHttpTest
    {
        const string Token = "fake-access-token-0123";
        const string Api = "https://misoca.example.test/api/v3/";

        static MisocaTableDefinition Table(string name) => MisocaSchema.Find(name)!;

        static string Contact(long id, bool trashed = false) => $"{{\"id\":{id},\"recipient_name\":\"送り先{id}\",\"trashed\":{(trashed ? "true" : "false")}}}";

        static string Invoice(long id, string? trashedAt = null)
            => $"{{\"id\":{id},\"issue_date\":\"2026-05-31\",\"created_at\":\"2026-05-31T18:00:00.000+09:00\",\"trashed_at\":{(trashedAt == null ? "null" : "\"" + trashedAt + "\"")},\"body\":{{\"total_amount\":\"1000.5\"}},\"items\":[{{\"name\":\"a\"}}]}}";

        static void Link(HttpResponseMessage response, string url) => response.Headers.TryAddWithoutValidation("Link", $"<{url}>; rel=\"next\", <{url}>; rel=\"last\"");

        static async Task<MisocaException> ThrowsAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (MisocaException e)
            {
                return e;
            }
            throw new AssertionException("MisocaException was not thrown.");
        }

        // ---------------------------------------------------------------- 要求の形・値

        [Test]
        public async Task 一覧はBearerとAcceptを付けて全ページを読み値を列の型にする()
        {
            var http = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(2)},{Invoice(1)}]", e => Link(e, Api + "invoices?type=untrashed&per_page=100&page=2"))
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(3, "2026-06-01T00:00:00Z")},{Invoice(4)}]");
            var connection = FakeHttp.Connect(http, "AccessToken=" + Token);

            var rows = await connection.ReadRowsAsync(Table("invoices"), new AllRows(), 100);

            Assert.That(http.Requests.Select(e => e.Uri.ToString()), Is.EqualTo(new[]
            {
                Api + "invoices?type=untrashed&per_page=100",
                Api + "invoices?type=untrashed&per_page=100&page=2",
            }));
            Assert.That(http.Requests.Select(e => e.Authorization), Is.All.EqualTo("Bearer " + Token));
            Assert.That(http.Requests.Select(e => e.Accept), Is.All.EqualTo("application/json"));
            //ごみ箱の行 (3) は外す
            Assert.That(rows.Select(e => e["id"]), Is.EqualTo(new object[] { 2L, 1L, 4L }));
            var row = rows[0];
            Assert.That(row["issue_date"], Is.EqualTo(new DateOnly(2026, 5, 31)));
            Assert.That(row["created_at"], Is.EqualTo(new DateTime(2026, 5, 31, 9, 0, 0, DateTimeKind.Utc)));
            Assert.That(((DateTime)row["created_at"]!).Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(row["body_total_amount"], Is.EqualTo(1000.5m));
            Assert.That(row["items"], Is.EqualTo("[{\"name\":\"a\"}]"));
            Assert.That(row["subject"], Is.Null);
        }

        [Test]
        public async Task 取引先の一覧はページの指定を付けずLinkがあればたどる()
        {
            var http = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, $"[{Contact(1)},{Contact(2, true)}]", e => Link(e, Api + "contacts?page=2"))
                .Enqueue(HttpStatusCode.OK, $"[{Contact(3)},{Contact(1)}]");
            var connection = FakeHttp.Connect(http, "AccessToken=" + Token);

            var rows = await connection.ReadRowsAsync(Table("contacts"), new AllRows(), 100);

            Assert.That(http.Requests[0].Uri.ToString(), Is.EqualTo(Api + "contacts"));
            //非表示 (2) は外し、同じ ID は 1 度だけ
            Assert.That(rows.Select(e => e["id"]), Is.EqualTo(new object[] { 1L, 3L }));
        }

        [TestCase("https://other.example.test/api/v3/contacts?page=2")]
        [TestCase("https://misoca.example.test/oauth2/token")]
        [TestCase("http://misoca.example.test/api/v3/contacts?page=2")]
        [TestCase("https://misoca.example.test:8443/api/v3/contacts?page=2")]
        [TestCase("https://misoca.example.test/contacts?page=2")]
        public async Task LinkをたどるときAPIの外を指す次ページはたどらずトークンを送らない(string next)
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.OK, $"[{Contact(1)}]", e => Link(e, next));
            var connection = FakeHttp.Connect(http, "AccessToken=" + Token);

            var ex = await ThrowsAsync(() => connection.ReadRowsAsync(Table("contacts"), new AllRows(), 100));

            Assert.That(ex.Message, Does.Contain("outside of the API"));
            Assert.That(ex.Message, Does.Not.Contain("example.test"));
            Assert.That(http.Requests, Has.Count.EqualTo(1));
        }

        //書類・品目 (page・per_page を持つ一覧) は Link の URL をたどらず、最初の要求のクエリ + page=n で次を読む (Link は「次があるか」の印)
        [TestCase("https://misoca.example.test/api/v3/invoices?page=2")]
        [TestCase("https://misoca.example.test/invoices?page=2")]
        [TestCase("https://other.example.test/api/v3/invoices?page=2")]
        [TestCase("/api/v3/invoices?page=2")]
        public async Task 書類の一覧はLinkのURLをたどらず最初のクエリにpageを足して読む(string next)
        {
            var http = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(3)},{Invoice(2)}]", e => Link(e, next))
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(1)}]", e => Link(e, next))
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(4)}]");
            var rows = await FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100);

            Assert.That(http.Requests.Select(e => e.Uri.ToString()), Is.EqualTo(new[]
            {
                Api + "invoices?type=untrashed&per_page=100",
                Api + "invoices?type=untrashed&per_page=100&page=2",
                Api + "invoices?type=untrashed&per_page=100&page=3",
            }));
            Assert.That(rows.Select(e => e["id"]), Is.EqualTo(new object[] { 3L, 2L, 1L, 4L }));
        }

        [Test]
        public async Task 同じページをくり返す応答と空のページの先の次は止める()
        {
            //Link をたどる一覧: 同じ URL をくり返す
            var same = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, $"[{Contact(1)}]", e => Link(e, Api + "contacts?page=2"))
                .Enqueue(HttpStatusCode.OK, $"[{Contact(2)}]", e => Link(e, Api + "contacts?page=2"));
            Assert.That((await ThrowsAsync(() => FakeHttp.Connect(same, "AccessToken=" + Token).ReadRowsAsync(Table("contacts"), new AllRows(), 100))).Message, Does.Contain("did not end"));

            //ページを組む一覧: 次のページが前と同じ行だけで、まだ次がある
            var repeated = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(1)}]", e => Link(e, Api + "invoices?page=2"))
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(1)}]", e => Link(e, Api + "invoices?page=3"));
            Assert.That((await ThrowsAsync(() => FakeHttp.Connect(repeated, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100))).Message, Does.Contain("did not end"));
            Assert.That(repeated.Requests, Has.Count.EqualTo(2));

            var empty = new FakeHttp().Enqueue(HttpStatusCode.OK, "[]", e => Link(e, Api + "invoices?page=2"));
            Assert.That((await ThrowsAsync(() => FakeHttp.Connect(empty, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100))).Message, Does.Contain("did not end"));
        }

        [Test]
        public async Task 上限を超えたら切り捨てずに例外()
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.OK, $"[{Invoice(1)},{Invoice(2)},{Invoice(3)}]");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 2));
            Assert.That(ex.Message, Does.Contain("more than 2 rows").And.Contain("MaxRows"));
        }

        [Test]
        public async Task IDで1件ずつ読み無い行とごみ箱の行は返さない()
        {
            var http = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, Invoice(5))
                .Enqueue(HttpStatusCode.NotFound, "{\"reasons\":[\"Not Found\"]}")
                .Enqueue(HttpStatusCode.OK, Invoice(7, "2026-06-01T00:00:00Z"));
            var rows = await FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new RowsById(new List<long> { 5, 6, 7 }), 100);

            Assert.That(http.Requests.Select(e => e.Uri.ToString()), Is.EqualTo(new[] { Api + "invoice/5", Api + "invoice/6", Api + "invoice/7" }));
            Assert.That(rows.Select(e => e["id"]), Is.EqualTo(new object[] { 5L }));
        }

        [TestCase("{\"id\":1,\"issue_date\":\"31/05/2026\"}", "a date")]
        [TestCase("{\"id\":1,\"created_at\":\"yesterday\"}", "a date and time")]
        [TestCase("{\"id\":1,\"contact_id\":\"x\"}", "an integer")]
        [TestCase("{\"issue_date\":\"2026-05-31\"}", "without an id")]
        public async Task 読めない値は別の値にせず例外(string json, string message)
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.OK, $"[{json}]");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100));
            Assert.That(ex.Message, Does.Contain(message));
        }

        // ---------------------------------------------------------------- やり直し・分類

        [TestCase(HttpStatusCode.TooManyRequests)]
        [TestCase(HttpStatusCode.BadGateway)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        [TestCase(HttpStatusCode.GatewayTimeout)]
        public async Task 読み出しは一時的な失敗をやり直しRetryAfterを守る(HttpStatusCode status)
        {
            var delays = new List<TimeSpan>();
            var http = new FakeHttp()
                .Enqueue(status, "{\"reasons\":[\"busy\"]}", e => e.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7)))
                .Throw(FakeHttp.NotSent())
                .Throw(new HttpRequestException("reset (fake)"))
                .Enqueue(HttpStatusCode.OK, $"[{Invoice(1)}]");
            var rows = await FakeHttp.Connect(http, "AccessToken=" + Token, delays).ReadRowsAsync(Table("invoices"), new AllRows(), 100);

            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(http.Requests, Has.Count.EqualTo(4));
            Assert.That(delays[0], Is.EqualTo(TimeSpan.FromSeconds(7)));
            Assert.That(delays, Has.Count.EqualTo(3));
        }

        [Test]
        public async Task 読み出しのやり直しは4回までで長すぎるRetryAfterは待たない()
        {
            var delays = new List<TimeSpan>();
            var http = new FakeHttp();
            for (var i = 0; i < 4; i++) http.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"reasons\":[\"maintenance\"]}");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token, delays).ReadRowsAsync(Table("invoices"), new AllRows(), 100));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.ServiceUnavailable));
            Assert.That(ex.Message, Does.Contain("maintenance").And.Contain("HTTP 503"));
            Assert.That(http.Requests, Has.Count.EqualTo(4));

            var longWait = new FakeHttp().Enqueue(HttpStatusCode.TooManyRequests, "{}", e => e.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3600)));
            var throttled = await ThrowsAsync(() => FakeHttp.Connect(longWait, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100));
            Assert.That(throttled.Kind, Is.EqualTo(MisocaErrorKind.ServiceUnavailable));
            Assert.That(longWait.Requests, Has.Count.EqualTo(1));
        }

        [TestCase(HttpStatusCode.Unauthorized, MisocaErrorKind.Authentication)]
        [TestCase(HttpStatusCode.Forbidden, MisocaErrorKind.Forbidden)]
        [TestCase(HttpStatusCode.NotFound, MisocaErrorKind.NotFound)]
        [TestCase(HttpStatusCode.Conflict, MisocaErrorKind.Conflict)]
        [TestCase(HttpStatusCode.UnprocessableEntity, MisocaErrorKind.InvalidRequest)]
        [TestCase(HttpStatusCode.BadRequest, MisocaErrorKind.InvalidRequest)]
        [TestCase(HttpStatusCode.InternalServerError, MisocaErrorKind.ServiceUnavailable)]
        [TestCase(HttpStatusCode.Found, MisocaErrorKind.Unknown)]
        public async Task 読み出しのエラーの分類と文言にトークンとホストを入れない(HttpStatusCode status, MisocaErrorKind kind)
        {
            var http = new FakeHttp();
            for (var i = 0; i < 4; i++) http.Enqueue(status, "{\"reasons\":[\"理由1\",\"理由2\"]}", e => e.Headers.Location = new Uri("https://elsewhere.example.test/"));
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100));

            Assert.That(ex.Kind, Is.EqualTo(kind));
            Assert.That(ex.StatusCode, Is.EqualTo(status));
            Assert.That(ex.Message, Does.Contain("理由1; 理由2"));
            Assert.That(ex.Message, Does.Not.Contain(Token).And.Not.Contain("example.test"));
            //リダイレクトには従わない
            Assert.That(http.Requests.Select(e => e.Uri.Host), Is.All.EqualTo("misoca.example.test"));
        }

        // ---------------------------------------------------------------- 書き込み

        static JsonObject Body() => new() { ["recipient_name"] = "作成のテスト" };

        [Test]
        public async Task 作成はJSONを1回送りIDを返す()
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.Created, "{\"id\":2101,\"recipient_name\":\"作成のテスト\"}");
            var id = await FakeHttp.Connect(http, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body());

            Assert.That(id, Is.EqualTo(2101));
            var request = http.Requests.Single();
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri.ToString(), Is.EqualTo(Api + "contact_group"));
            Assert.That(request.ContentType, Is.EqualTo("application/json; charset=utf-8"));
            Assert.That(JsonNode.Parse(request.Body!)!["recipient_name"]!.GetValue<string>(), Is.EqualTo("作成のテスト"));
        }

        [TestCase(HttpStatusCode.TooManyRequests, MisocaErrorKind.ServiceUnavailable)]
        [TestCase(HttpStatusCode.ServiceUnavailable, MisocaErrorKind.WriteResultUnknown)]
        [TestCase(HttpStatusCode.InternalServerError, MisocaErrorKind.WriteResultUnknown)]
        [TestCase(HttpStatusCode.Found, MisocaErrorKind.WriteResultUnknown)]
        [TestCase(HttpStatusCode.UnprocessableEntity, MisocaErrorKind.InvalidRequest)]
        [TestCase(HttpStatusCode.Forbidden, MisocaErrorKind.Forbidden)]
        public async Task 書き込みは送り直さず結果が分からない失敗は結果不明(HttpStatusCode status, MisocaErrorKind kind)
        {
            var http = new FakeHttp().Enqueue(status, "{\"reasons\":[\"x\"]}").Enqueue(HttpStatusCode.Created, "{\"id\":1}");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(kind));
            Assert.That(http.Requests, Has.Count.EqualTo(1));
            if (kind == MisocaErrorKind.WriteResultUnknown) Assert.That(ex.Message, Does.Contain("Check the data in Misoca"));
        }

        [Test]
        public async Task 書き込みの通信の失敗はつながる前なら送っていない後なら結果不明()
        {
            var notSent = new FakeHttp().Throw(FakeHttp.NotSent());
            var ex = await ThrowsAsync(() => FakeHttp.Connect(notSent, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.ServiceUnavailable));
            Assert.That(ex.Message, Does.Contain("nothing was sent"));

            var lost = new FakeHttp().Throw(new HttpRequestException("reset (fake)"));
            ex = await ThrowsAsync(() => FakeHttp.Connect(lost, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.WriteResultUnknown));
            Assert.That(lost.Requests, Has.Count.EqualTo(1));

            var timeout = new FakeHttp().Throw(new TaskCanceledException("timeout (fake)"));
            ex = await ThrowsAsync(() => FakeHttp.Connect(timeout, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.WriteResultUnknown));
        }

        [TestCase("{\"recipient_name\":\"no id\"}")]
        [TestCase("")]
        [TestCase("not json")]
        public async Task 作成の応答にIDが無ければ結果不明(string body)
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.Created, body);
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.WriteResultUnknown));
        }

        // ---------------------------------------------------------------- 利用者の確かめ・トークン

        [Test]
        public async Task ExpectedUserIdは最初に1回だけ確かめ違えば何も送らない()
        {
            var http = new FakeHttp()
                .Enqueue(HttpStatusCode.OK, "{\"id\":123,\"email\":\"user@example.com\"}")
                .Enqueue(HttpStatusCode.OK, "[]")
                .Enqueue(HttpStatusCode.OK, "[]");
            var connection = FakeHttp.Connect(http, "AccessToken=" + Token + ";ExpectedUserId=123");
            await connection.ReadRowsAsync(Table("invoices"), new AllRows(), 100);
            await connection.ReadRowsAsync(Table("invoices"), new AllRows(), 100);
            Assert.That(http.Requests.Select(e => e.Uri.AbsolutePath), Is.EqualTo(new[] { "/api/v3/user/me", "/api/v3/invoices", "/api/v3/invoices" }));

            var other = new FakeHttp().Enqueue(HttpStatusCode.OK, "{\"id\":999,\"email\":\"other@example.com\"}");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(other, "AccessToken=" + Token + ";ExpectedUserId=123").CreateAsync(Table("contact_groups"), Body()));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.UserMismatch));
            Assert.That(ex.Message, Does.Not.Contain("999").And.Not.Contain("other@example.com"));
            Assert.That(other.Requests, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 固定のトークンは更新せず401は認証の失敗()
        {
            var http = new FakeHttp().Enqueue(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_token\"}").Enqueue(HttpStatusCode.OK, "[]");
            var ex = await ThrowsAsync(() => FakeHttp.Connect(http, "AccessToken=" + Token).ReadRowsAsync(Table("invoices"), new AllRows(), 100));
            Assert.That(ex.Kind, Is.EqualTo(MisocaErrorKind.Authentication));
            Assert.That(ex.Message, Does.Contain("AccessToken of the connection string"));
            Assert.That(http.Requests, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task PDFはバイト列で無ければnull()
        {
            var pdf = new byte[] { 0x25, 0x50, 0x44, 0x46 };
            var http = new FakeHttp()
                .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) })
                .Enqueue(HttpStatusCode.NotFound, "{\"reasons\":[\"Not Found\"]}");
            var connection = FakeHttp.Connect(http, "AccessToken=" + Token);

            Assert.That(await connection.GetInvoicePdfAsync(5), Is.EqualTo(pdf));
            Assert.That(await connection.GetEstimatePdfAsync(6), Is.Null);
            Assert.That(http.Requests.Select(e => e.Uri.ToString()), Is.EqualTo(new[] { Api + "invoice/5/pdf", Api + "estimate/6/pdf" }));
            Assert.That(http.Requests[0].Accept, Is.EqualTo("application/pdf"));
        }
    }
}
