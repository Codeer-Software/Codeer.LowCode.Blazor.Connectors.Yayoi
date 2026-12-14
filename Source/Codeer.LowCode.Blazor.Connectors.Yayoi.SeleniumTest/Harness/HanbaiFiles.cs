using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Harness
{
    /// <summary>取り込ませる弥生販売のファイル (作り物) を作る。列の並びはライブラリの定義 (弥生販売 27) から引く。</summary>
    static class HanbaiFiles
    {
        static readonly Encoding ShiftJis = CreateShiftJis();

        static Encoding CreateShiftJis()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }

        public static string Decode(byte[] content) => ShiftJis.GetString(content);

        /// <summary>売上明細の 1 行 (必須の列を埋めたもの。over で上書き)。</summary>
        public static string SalesRow(string slipNumber, int lineNo, string date = "20261201", string amount = "1000", string taxCategory = "13", Dictionary<string, string>? over = null)
        {
            var values = new Dictionary<string, string>
            {
                ["削除マーク"] = "1",
                ["締めフラグ"] = "1",
                ["伝票日付"] = date,
                ["伝票番号"] = slipNumber,
                ["伝票区分"] = "24",
                ["取引区分"] = "1",
                ["税転嫁"] = "1",
                ["金額端数処理"] = "1",
                ["税端数処理"] = "1",
                ["得意先コード"] = "0001",
                ["得意先名称"] = "サンプル商店",
                ["行番号"] = lineNo.ToString(),
                ["明細区分"] = "1",
                ["商品コード"] = "A-001",
                ["商品名/入金内容"] = "テスト用部品A",
                ["課税区分"] = taxCategory,
                ["数量"] = "2",
                ["単価"] = "500",
                ["金額"] = amount,
            };
            foreach (var (key, value) in over ?? []) values[key] = value;
            var layout = YayoiHanbaiLayout.Hanbai27.Find(YayoiHanbaiRecordKind.SalesLine)!;
            var known = layout.Columns.Where(e => e.Key != null).Select(e => e.Key!).ToHashSet();
            foreach (var key in values.Keys) if (!known.Contains(key)) throw new ArgumentException($"The sales line has no column '{key}'.");
            return string.Join(",", layout.Columns.Select(e => e.Key != null && values.TryGetValue(e.Key, out var v) ? v : ""));
        }

        /// <summary>行を CR LF でつないで Shift-JIS にしたファイルを一時フォルダに書く。</summary>
        public static string Write(string directory, string name, params string[] lines)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, ShiftJis.GetBytes(string.Concat(lines.Select(e => e + "\r\n"))));
            return path;
        }
    }
}
