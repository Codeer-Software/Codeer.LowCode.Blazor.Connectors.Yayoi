using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>受注伝票の取り込みファイルを書く。会社名・商品名は作り物。</summary>
    public class HanbaiWriteTest
    {
        static YayoiHanbaiOrderLine Line(string product = "00A01", decimal? quantity = 1, decimal? price = 1000, decimal? amount = 1000, int lineType = 1, string? remarks = null)
            => new() { LineType = lineType, ProductCode = product, ProductName = "テスト部品", TaxCategory = 13, Unit = "個", Quantity = quantity, UnitPrice = price, Amount = amount, Remarks = remarks };

        static YayoiHanbaiOrder Order(string number, params YayoiHanbaiOrderLine[] lines) => Make(number, lines.Length == 0 ? [Line()] : lines);

        static YayoiHanbaiOrder Make(string number, YayoiHanbaiOrderLine[]? lines = null, string customer = "0001", DateOnly? due = null, IReadOnlyDictionary<string, string>? values = null) => new()
        {
            SlipNumber = number,
            SlipDate = new DateOnly(2026, 12, 1),
            CustomerCode = customer,
            TradeType = 1,
            TaxTransfer = 1,
            AmountRounding = 1,
            TaxRounding = 1,
            DeliveryDueDate = due ?? new DateOnly(2026, 12, 10),
            CustomerName = "㈱髙テスト商事",
            Values = values,
            Lines = lines ?? [Line()],
        };

        [Test]
        public void 列の位置_項目一覧40から41ページ()
        {
            var result = YayoiHanbaiWriter.WriteOrders([Order("00000123", Line("00A01", 2, 1500.25m, 3001), Line("00B02", 1.5m, 100, 150))]);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var rows = TestFiles.ReadCsv(result.Content!, TestFiles.ShiftJis);
            Assert.That(rows, Has.Count.EqualTo(2));
            var r = rows[0];
            Assert.That(r, Has.Count.EqualTo(51));
            //項目一覧の No. (1 から) で見る
            string C(int no) => r[no - 1];
            Assert.Multiple(() =>
            {
                Assert.That(C(1), Is.EqualTo("1"), "削除マーク");
                Assert.That(C(2), Is.EqualTo(""), "締めフラグ");
                Assert.That(C(4), Is.EqualTo("20261201"), "伝票日付");
                Assert.That(C(5), Is.EqualTo("00000123"), "伝票番号 (先頭のゼロを残す)");
                Assert.That(C(6), Is.EqualTo("21"), "伝票区分");
                Assert.That(C(7), Is.EqualTo("1"), "取引区分");
                Assert.That(C(11), Is.EqualTo("0001"), "得意先コード");
                Assert.That(C(14), Is.EqualTo("1"), "行番号");
                Assert.That(C(15), Is.EqualTo("1"), "明細区分");
                Assert.That(C(16), Is.EqualTo("00A01"), "商品コード");
                Assert.That(C(17), Is.EqualTo(""), "空白");
                Assert.That(C(18), Is.EqualTo("テスト部品"), "商品名");
                Assert.That(C(19), Is.EqualTo("13"), "課税区分");
                Assert.That(C(20), Is.EqualTo("個"), "単位");
                Assert.That(C(24), Is.EqualTo("2"), "数量");
                Assert.That(C(25), Is.EqualTo("1500.25"), "単価");
                Assert.That(C(26), Is.EqualTo("3001"), "金額");
                Assert.That(C(32), Is.EqualTo("20261210"), "納入期日");
                Assert.That(C(39), Is.EqualTo("㈱髙テスト商事"), "得意先名称");
                Assert.That(rows[1][14 - 1], Is.EqualTo("2"), "2 行目の行番号");
                Assert.That(rows[1][24 - 1], Is.EqualTo("1.5"), "2 行目の数量");
            });
            Assert.That(result.SlipCount, Is.EqualTo(1));
            Assert.That(result.LineCount, Is.EqualTo(2));
            Assert.That(result.TotalAmount, Is.EqualTo(3151m));
        }

        [Test]
        public void 書いて読む()
        {
            var orders = new[]
            {
                Order("1", Line("00A01"), Line("ZZ", null, null, null, lineType: 5, remarks: "摘要")),
                Order("2", Line("00B02", 3, 200, 600)),
            };
            var written = YayoiHanbaiWriter.WriteOrders(orders);
            Assert.That(written.IsAccepted, Is.True, string.Join("\n", written.Errors));
            var read = YayoiHanbaiReader.ReadOrderLines(written.Content!);
            Assert.That(read.IsAccepted, Is.True, string.Join("\n", read.Errors));
            Assert.That(read.ContentHash, Is.EqualTo(written.ContentHash));
            var file = read.Content!;
            Assert.That(file.Slips.Select(e => e.SlipNumber), Is.EqualTo(new[] { "1", "2" }));
            Assert.That(file.Slips[0].Lines.Select(e => e.LineType), Is.EqualTo(new[] { 1, 5 }));
            Assert.That(file.Slips[0].Lines[1].Remarks, Is.EqualTo("摘要"));
            Assert.That(file.Lines[0].CustomerName, Is.EqualTo("㈱髙テスト商事"));
            Assert.That(file.Lines[0].ProductCode, Is.EqualTo("00A01"));
            Assert.That(file.Slips[1].Lines[0].Quantity, Is.EqualTo(3m));
            Assert.That(file.TotalAmount, Is.EqualTo(written.TotalAmount));
        }

        [Test]
        public void 拡張文字のバイト()
        {
            var result = YayoiHanbaiWriter.WriteOrders([Order("1")]);
            var bytes = result.Content!;
            //㈱ は NEC 特殊文字 0x878A、髙 は IBM 拡張 0xFBFC (Windows の CP932 の表)
            Assert.That(IndexOf(bytes, [0x87, 0x8A]), Is.GreaterThanOrEqualTo(0));
            Assert.That(IndexOf(bytes, [0xFB, 0xFC]), Is.GreaterThanOrEqualTo(0));
            Assert.That(bytes.Contains((byte)'?'), Is.False);
        }

        static int IndexOf(byte[] data, byte[] pattern)
        {
            for (var i = 0; i + pattern.Length <= data.Length; i++)
            {
                if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern)) return i;
            }
            return -1;
        }

        [Test]
        public void 表せない文字はエラー()
        {
            foreach (var name in new[] { "𠮷野テスト", "テスト〜部品", "テスト−部品", "テスト😀" })
            {
                var line = new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "A", ProductName = name, TaxCategory = 13 };
                var result = YayoiHanbaiWriter.WriteOrders([Order("1", line)]);
                Assert.That(result.IsAccepted, Is.False, name);
                Assert.That(result.Content, Is.Null);
                var error = result.Errors.Single();
                Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.UnrepresentableCharacter), name);
                Assert.That(error.ColumnNumber, Is.EqualTo(18));
                Assert.That(error.SourceIndex, Is.EqualTo(0));
                Assert.That(error.SourceLineIndex, Is.EqualTo(0));
                Assert.That(error.LineNumber, Is.EqualTo(1));
            }
            //改行も不可
            var newline = YayoiHanbaiWriter.WriteOrders([Order("1", new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "A", Remarks = "a\nb", TaxCategory = 13 })]);
            Assert.That(newline.Errors.Single().ColumnNumber, Is.EqualTo(31));
        }

        [Test]
        public void 長すぎる値は切り捨てずにエラー()
        {
            //商品名は 80 バイト。全角 40 文字はちょうど、41 文字は超える
            var ok = YayoiHanbaiWriter.WriteOrders([Order("1", new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "A", ProductName = new string('品', 40), TaxCategory = 13 })]);
            Assert.That(ok.IsAccepted, Is.True, string.Join("\n", ok.Errors));
            var ng = YayoiHanbaiWriter.WriteOrders([Order("1", new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "A", ProductName = new string('品', 41), TaxCategory = 13 })]);
            var error = ng.Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.TooLong));
            Assert.That(error.ColumnNumber, Is.EqualTo(18));
            //得意先コードは 14 桁
            var code = YayoiHanbaiWriter.WriteOrders([Make("1", customer: "123456789012345")]);
            Assert.That(code.Errors.Single().ColumnNumber, Is.EqualTo(11));
            //数量は合計 7 桁
            var quantity = YayoiHanbaiWriter.WriteOrders([Order("1", Line(quantity: 1234.5678m))]);
            Assert.That(quantity.Errors.Single().Kind, Is.EqualTo(YayoiFileErrorKind.TooLong));
            Assert.That(quantity.Errors.Single().ColumnNumber, Is.EqualTo(24));
        }

        [Test]
        public void 伝票の項目のエラーは1度だけ()
        {
            var result = YayoiHanbaiWriter.WriteOrders([Make("1", [Line(), Line(), Line()], customer: "")]);
            var error = result.Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.RequiredMissing));
            Assert.That(error.ColumnNumber, Is.EqualTo(11));
            Assert.That(error.SourceLineIndex, Is.EqualTo(0));
        }

        [Test]
        public void 必須と数の検査()
        {
            var errors = YayoiHanbaiWriter.WriteOrders(
            [
                Order("1", new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "", TaxCategory = 13 }),
                Order("2", Line(price: 1.23456m)),
                Order("3", Line(amount: 10.5m)),
                Order("4", Line(lineType: 2)),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.RequiredMissing, 0, 16),
                (YayoiFileErrorKind.InvalidNumber, 1, 25),
                (YayoiFileErrorKind.InvalidNumber, 2, 26),
                (YayoiFileErrorKind.UnknownLineType, 3, 15),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 伝票番号の検査()
        {
            var errors = YayoiHanbaiWriter.WriteOrders([Order("00000001"), Order("1"), Order("123456789"), Order("A1")]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.DuplicateSlipNumber, 1),
                (YayoiFileErrorKind.TooLong, 2),
                (YayoiFileErrorKind.InvalidNumber, 3),
            }), string.Join("\n", errors));
            Assert.That(errors.All(e => e.ColumnNumber == 5), Is.True);
            var empty = YayoiHanbaiWriter.WriteOrders([Order("")]).Errors.Single();
            Assert.That(empty.Kind, Is.EqualTo(YayoiFileErrorKind.RequiredMissing));
            Assert.That(empty.ColumnNumber, Is.EqualTo(5));
        }

        [Test]
        public void 明細の数と納入期日()
        {
            var lines = Enumerable.Range(0, 101).Select(_ => Line()).ToArray();
            var errors = YayoiHanbaiWriter.WriteOrders(
            [
                Order("1", lines),
                Make("2", []),
                Make("3", due: new DateOnly(2026, 11, 30)),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.TooManyLines, 0),
                (YayoiFileErrorKind.NoLines, 1),
                (YayoiFileErrorKind.InvalidDate, 2),
            }), string.Join("\n", errors));
            Assert.That(YayoiHanbaiWriter.WriteOrders([Order("1", lines.Take(100).ToArray())]).IsAccepted, Is.True);
        }

        [Test]
        public void ほかの列の値()
        {
            var order = Make("1", values: new Dictionary<string, string> { ["締めフラグ"] = "1", ["プロジェクト主コード"] = "P01" });
            var result = YayoiHanbaiWriter.WriteOrders([order]);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var row = TestFiles.ReadCsv(result.Content!, TestFiles.ShiftJis)[0];
            Assert.That(row[2 - 1], Is.EqualTo("1"));
            Assert.That(row[40 - 1], Is.EqualTo("P01"));

            var errors = YayoiHanbaiWriter.WriteOrders(
            [
                Make("1", values: new Dictionary<string, string> { ["無い列"] = "1" }),
                Make("2", values: new Dictionary<string, string> { ["得意先コード"] = "0002" }),
                Make("3", values: new Dictionary<string, string> { ["締めフラグ"] = "x" }),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.InvalidValue, 0),
                (YayoiFileErrorKind.InvalidValue, 1),
                (YayoiFileErrorKind.InvalidNumber, 2),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 明細のValuesで伝票と別の値にした列は2行目以降も検査する()
        {
            var slipValues = new Dictionary<string, string> { ["プロジェクト主コード"] = "P01" };
            static YayoiHanbaiOrderLine WithProject(string code) => new() { LineType = 1, ProductCode = "A", TaxCategory = 13, Values = new Dictionary<string, string> { ["プロジェクト主コード"] = code } };
            var result = YayoiHanbaiWriter.WriteOrders([Make("1", [Line(), WithProject("P01"), WithProject(new string('P', 11)), WithProject("P😀")], values: slipValues)]);

            Assert.That(result.IsAccepted, Is.False);
            Assert.That(result.Errors.Select(e => (e.Kind, e.SourceLineIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.TooLong, 2, 40),
                (YayoiFileErrorKind.UnrepresentableCharacter, 3, 40),
            }), string.Join("\n", result.Errors));
        }

        [Test]
        public void 区切りを含む値は引用符で囲む()
        {
            var result = YayoiHanbaiWriter.WriteOrders([Order("1", new YayoiHanbaiOrderLine { LineType = 1, ProductCode = "A", ProductName = "部品,\"大\"", TaxCategory = 13 })]);
            var text = TestFiles.ShiftJis.GetString(result.Content!);
            Assert.That(text, Does.Contain(",\"部品,\"\"大\"\"\","));
            var read = YayoiHanbaiReader.ReadOrderLines(result.Content!);
            Assert.That(read.Content!.Lines[0].ProductName, Is.EqualTo("部品,\"大\""));
        }

        [Test]
        public void 同じ入力は同じバイト列とハッシュ()
        {
            var a = YayoiHanbaiWriter.WriteOrders([Order("1"), Order("2")]);
            var b = YayoiHanbaiWriter.WriteOrders([Order("1"), Order("2")]);
            Assert.That(a.Content, Is.EqualTo(b.Content));
            Assert.That(a.ContentHash, Is.EqualTo(b.ContentHash));
            Assert.That(a.ContentHash, Has.Length.EqualTo(64));
            Assert.That(YayoiHanbaiWriter.WriteOrders([Order("1"), Order("3")]).ContentHash, Is.Not.EqualTo(a.ContentHash));
        }
    }
}
