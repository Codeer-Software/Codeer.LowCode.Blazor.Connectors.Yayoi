using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using System.Text;
using System.Text.Json;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Live
{
    /// <summary>
    /// 実物の応答の形を、値を伏せて出す (実装の前提 = Docs/Misoca-API.md の推測を確かめる材料)。合否は付けない (いつも成功)。
    /// 出すのは形だけ: 数字は 9、英字は a / A、かなと漢字は あ に置き換える。キーの名前・JSON の型・区切りの文字はそのまま。
    /// トークンの応答の形は出さない: 得るにはトークンを更新することになり (更新でリフレッシュトークンが替わり得る)、診断のためにそれはしない。
    /// トークンの応答の形は、Misoca-Live.md の手順で認可したときに自分で確かめる (TestEnvironment.md)。
    /// </summary>
    [NonParallelizable]
    public class LiveDiagnosticTest
    {
        static string Mask(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                sb.Append(c switch
                {
                    >= '0' and <= '9' => '9',
                    >= 'a' and <= 'z' => 'a',
                    >= 'A' and <= 'Z' => 'A',
                    _ when c > 0x7f => 'あ',
                    _ => c,
                });
            }
            return sb.ToString();
        }

        //キーと型と、文字なら伏せた形 (配列は最初の要素だけ)
        static string Shape(JsonElement e, int depth = 0) => e.ValueKind switch
        {
            JsonValueKind.Object when depth < 4 => "{" + string.Join(", ", e.EnumerateObject().Select(p => p.Name + ": " + Shape(p.Value, depth + 1))) + "}",
            JsonValueKind.Object => "{...}",
            JsonValueKind.Array => e.GetArrayLength() == 0 ? "[]" : "[" + Shape(e[0], depth + 1) + (e.GetArrayLength() > 1 ? ", ..." : "") + "]",
            JsonValueKind.String => "\"" + Mask(e.GetString()!) + "\"",
            JsonValueKind.Number => "number(" + Mask(e.GetRawText()) + ")",
            _ => e.ValueKind.ToString().ToLowerInvariant(),
        };

        static void Write(string line) => TestContext.Progress.WriteLine("[shape] " + line);

        [Test]
        public async Task 応答の形を伏せて出す()
        {
            var client = LiveFixture.Connection.Client;
            foreach (var table in new[] { "invoices", "estimates", "delivery_slips", "contacts" })
            {
                using var response = await client.SendAsync(HttpMethod.Get, table + "?type=untrashed&per_page=2", null, true);
                var root = response.Json?.RootElement;
                Write($"GET /{table} next link: {(response.NextUrl == null ? "(none)" : Mask(response.NextUrl))}");
                if (root is not { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
                {
                    Write($"GET /{table}: {(root is { } r ? Shape(r) : "no JSON")} (not an array with elements)");
                    continue;
                }
                var first = array[0];
                Write($"GET /{table} element has items: {(first.ValueKind == JsonValueKind.Object && first.TryGetProperty("items", out var items) ? items.ValueKind.ToString() : "no")}");
                Write($"GET /{table} element: {Shape(first)}");
            }

            using (var me = await client.SendAsync(HttpMethod.Get, "user/me", null, true))
            {
                Write("GET /user/me keys: " + (me.Json?.RootElement is { ValueKind: JsonValueKind.Object } o ? string.Join(", ", o.EnumerateObject().Select(p => p.Name + ":" + p.Value.ValueKind)) : "no object"));
            }

            Assert.Pass();
        }
    }
}
