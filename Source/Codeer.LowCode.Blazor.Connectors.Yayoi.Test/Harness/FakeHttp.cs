using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using System.Net;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness
{
    /// <summary>受けた要求の記録 (本文は文字)。</summary>
    public sealed record FakeRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Accept, string? ContentType, string? Body);

    /// <summary>
    /// 偽物の HTTP (要求の形・エラーの分類・やり直しを確かめる)。応答は順に並べた関数で返す (足りなければ 500)。
    /// 例外を投げる関数を並べると、その要求は通信の失敗になる。
    /// </summary>
    public sealed class FakeHttp : HttpMessageHandler
    {
        readonly Queue<Func<FakeRequest, HttpResponseMessage>> _responses = new();

        public List<FakeRequest> Requests { get; } = new();

        public FakeHttp Enqueue(Func<FakeRequest, HttpResponseMessage> response)
        {
            _responses.Enqueue(response);
            return this;
        }

        public FakeHttp Enqueue(HttpStatusCode status, string? json = null, Action<HttpResponseMessage>? edit = null)
            => Enqueue(_ =>
            {
                var response = Json(status, json);
                edit?.Invoke(response);
                return response;
            });

        public FakeHttp Throw(Exception exception) => Enqueue(_ => throw exception);

        public static HttpResponseMessage Json(HttpStatusCode status, string? json)
            => new(status) { Content = json == null ? new ByteArrayContent(Array.Empty<byte>()) : new StringContent(json, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var recorded = new FakeRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), request.Headers.Accept.ToString(),
                request.Content?.Headers.ContentType?.ToString(), body);
            Requests.Add(recorded);
            var response = _responses.Count == 0 ? Json(HttpStatusCode.InternalServerError, "{\"reasons\":[\"no response queued\"]}") : _responses.Dequeue()(recorded);
            response.RequestMessage = request;
            return response;
        }

        /// <summary>つながる前の失敗 (送っていない)。</summary>
        public static HttpRequestException NotSent() => new(HttpRequestError.ConnectionError, "connection refused (fake)");

        /// <summary>この偽物を使う接続 (待ち時間は記録するだけ)。</summary>
        internal static MisocaConnection Connect(FakeHttp http, string connectionString, List<TimeSpan>? delays = null, Func<DateTimeOffset>? now = null)
        {
            var settings = MisocaConnectionSettings.FromDataSource(new Codeer.LowCode.Blazor.SystemSettings.DataSource
            {
                Name = "MI",
                DataSourceType = Codeer.LowCode.Blazor.SystemSettings.DataSourceType.Connector,
                ConnectionString = "Provider=Misoca;BaseUrl=https://misoca.example.test;" + connectionString,
            })!;
            var connection = new MisocaConnection(settings, http)
            {
                Delay = e =>
                {
                    delays?.Add(e);
                    return Task.CompletedTask;
                },
            };
            if (now != null) connection.Now = now;
            return connection;
        }
    }
}
