using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Misoca.Mock;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Harness
{
    /// <summary>
    /// Misoca のモックを Kestrel で 127.0.0.1 の空きポートに立てる (Web アプリは別プロセスなので実ポートで待ち受ける)。
    /// データはテストのプロセスの中 (Mock) にあり、テストは画面の操作の結果をここで確かめる。
    /// </summary>
    public sealed class MockServer : IAsyncDisposable
    {
        //モックのアプリケーション (mock-data.json の架空の値)
        const string ClientId = "mock-client-id";
        const string ClientSecret = "mock-client-secret";

        readonly WebApplication _app;

        public MockMisoca Mock { get; }
        public string ServiceUrl { get; }

        MockServer(WebApplication app, MockMisoca mock, string serviceUrl)
        {
            _app = app;
            Mock = mock;
            ServiceUrl = serviceUrl;
        }

        /// <summary>付いている mock-data.json の初期データで起動する。</summary>
        public static async Task<MockServer> StartAsync()
        {
            var mock = MockMisoca.FromFile(Path.Combine(AppContext.BaseDirectory, "mock-data.json"));
            var serviceUrl = $"http://127.0.0.1:{FreePort.Get()}";
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseUrls(serviceUrl);
            builder.Logging.ClearProviders();
            var app = builder.Build();
            app.MapMockMisoca(mock);
            await app.StartAsync();
            return new MockServer(app, mock, serviceUrl);
        }

        /// <summary>Web アプリのトークンのファイル (一時フォルダの中)。</summary>
        public static string TokenFile(string root) => Path.Combine(root, "misoca-token.json");

        /// <summary>Web アプリの Misoca のデータソースの接続文字列 (トークンを更新する使い方。最初の認可でトークンのファイルができる)。</summary>
        public string ConnectionString(string root)
            => $"Provider=Misoca;BaseUrl={ServiceUrl};ClientId={ClientId};ClientSecret={ClientSecret};TokenFile={TokenFile(root)}";

        /// <summary>表の行のうち、項目 key の値が value の最初のもの (無ければ null)。ごみ箱・非表示の行も含む。</summary>
        public JsonObject? FindRow(string table, string key, string value)
            => Mock.Rows(table).FirstOrDefault(e => Text(e, key) == value);

        /// <summary>行の項目の値を文字で。空は null。</summary>
        public static string? Text(JsonObject row, string key)
        {
            var value = row[key];
            if (value == null) return null;
            var text = value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value.ToJsonString();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
