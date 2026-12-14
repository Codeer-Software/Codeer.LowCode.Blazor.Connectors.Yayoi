using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness
{
    /// <summary>販売・会計のファイルのテストの道具 (作り物のファイルを作る・書いたファイルを列に分ける)。</summary>
    static class TestFiles
    {
        public static Encoding ShiftJis { get; } = CreateShiftJis();

        static Encoding CreateShiftJis()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }

        /// <summary>行を CR LF でつないで Shift-JIS にする。</summary>
        public static byte[] Sjis(params string[] lines) => ShiftJis.GetBytes(string.Concat(lines.Select(e => e + "\r\n")));

        /// <summary>
        /// 弥生販売 27 の列の並びで 1 行を作る (キー → 値。ほかの列は空)。
        /// </summary>
        public static string Row(YayoiHanbaiRecordKind kind, IReadOnlyDictionary<string, string> values)
        {
            var layout = YayoiHanbaiLayout.Hanbai27.Find(kind)!;
            var fields = layout.Columns.Select(e => e.Key != null && values.TryGetValue(e.Key, out var v) ? Quote(v) : "");
            return string.Join(",", fields);
        }

        static string Quote(string value) => value.Contains(',') || value.Contains('"') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

        /// <summary>受注の明細の 1 行 (必須の列を埋めたもの。over で上書き)。</summary>
        public static string OrderRow(string slipNumber, int lineNo, string amount = "1000", Dictionary<string, string>? over = null)
            => SlipRow(YayoiHanbaiRecordKind.OrderLine, "21", slipNumber, lineNo, amount, over);

        /// <summary>売上の明細の 1 行。</summary>
        public static string SalesRow(string slipNumber, int lineNo, string amount = "1000", Dictionary<string, string>? over = null)
            => SlipRow(YayoiHanbaiRecordKind.SalesLine, "24", slipNumber, lineNo, amount, over);

        static string SlipRow(YayoiHanbaiRecordKind kind, string slipType, string slipNumber, int lineNo, string amount, Dictionary<string, string>? over)
        {
            var values = new Dictionary<string, string>
            {
                ["削除マーク"] = "1",
                ["締めフラグ"] = "1",
                ["伝票日付"] = "20261201",
                ["伝票番号"] = slipNumber,
                ["伝票区分"] = slipType,
                ["取引区分"] = "1",
                ["税転嫁"] = "1",
                ["金額端数処理"] = "1",
                ["税端数処理"] = "1",
                ["得意先コード"] = "0001",
                ["行番号"] = lineNo.ToString(),
                ["明細区分"] = "1",
                ["商品コード"] = "A-001",
                ["課税区分"] = "13",
                ["数量"] = "2",
                ["単価"] = "500",
                ["金額"] = amount,
                ["納入期日"] = "20261210",
            };
            foreach (var (key, value) in over ?? []) values[key] = value;
            return Row(kind, values);
        }

        /// <summary>CSV の 1 行を列に分ける (引用符に対応)。</summary>
        public static List<string> SplitCsv(string line)
        {
            var fields = new List<string>();
            var buffer = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { buffer.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else buffer.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { fields.Add(buffer.ToString()); buffer.Clear(); }
                else buffer.Append(c);
            }
            fields.Add(buffer.ToString());
            return fields;
        }

        /// <summary>バイト列を行ごとに列に分ける (末尾の空の行は除く)。</summary>
        public static List<List<string>> ReadCsv(byte[] content, Encoding encoding)
        {
            var text = encoding.GetString(content);
            Assert.That(text.EndsWith("\r\n"), Is.True, "the file ends with CR LF");
            return text[..^2].Split("\r\n").Select(SplitCsv).ToList();
        }
    }
}
