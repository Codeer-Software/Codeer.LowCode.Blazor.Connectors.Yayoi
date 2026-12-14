using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>デザイナの SpecDocs/Misoca.md の「表と列」が表の定義 (MisocaSchema) と同じか (列の載り漏れ・種類・作成で書けるか)。</summary>
    public class SpecDocsTest
    {
        static string Doc => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SpecDocs", "Misoca.md"));

        //表の節 ("### `invoices` (請求書)") ごとの列の行 ("| `列` | 種類 | ○ | 意味 |")
        static Dictionary<string, List<(string Name, string Kind, bool Writable)>> ReadTables()
        {
            var tables = new Dictionary<string, List<(string, string, bool)>>();
            List<(string, string, bool)>? current = null;
            foreach (var line in Doc.Split('\n').Select(e => e.TrimEnd('\r')))
            {
                var heading = Regex.Match(line, @"^### `(\w+)`");
                if (heading.Success)
                {
                    current = new();
                    tables[heading.Groups[1].Value] = current;
                    continue;
                }
                var row = Regex.Match(line, @"^\| `(\w+)` \| (\w+) \| (○?) \|");
                if (row.Success && current != null) current.Add((row.Groups[1].Value, row.Groups[2].Value, row.Groups[3].Value == "○"));
            }
            return tables;
        }

        [Test]
        public void 表と列が定義と同じ()
        {
            var tables = ReadTables();
            Assert.That(tables.Keys, Is.EqualTo(MisocaSchema.Tables.Select(e => e.Name)));
            foreach (var table in MisocaSchema.Tables)
            {
                Assert.That(tables[table.Name], Is.EqualTo(table.Columns.Select(e => (e.Name, e.Kind.ToString(), e.IsWritable)).ToList()), table.Name);
            }
        }

        [Test]
        public void 明細の書ける項目が載っている()
        {
            foreach (var key in MisocaSchema.Tables.SelectMany(e => e.WritableItemKeys).Distinct())
            {
                Assert.That(Doc, Does.Contain("`" + key + "`"), key);
            }
        }
    }
}
