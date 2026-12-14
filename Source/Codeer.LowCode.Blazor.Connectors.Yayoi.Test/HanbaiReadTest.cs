using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using System.Security.Cryptography;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>弥生販売が出力したファイル (作り物) を読む・検査する。会社名・人名は作り物。</summary>
    public class HanbaiReadTest
    {
        static string Customer(string code, string name, string kana = "", string address1 = "")
            => TestFiles.Row(YayoiHanbaiRecordKind.Customer, new Dictionary<string, string>
            {
                ["得意先コード"] = code, ["得意先名称"] = name, ["得意先フリガナ"] = kana, ["住所1"] = address1,
                ["取引区分"] = "1", ["単価種類"] = "1", ["税転嫁"] = "1",
            });

        static YayoiFileError Single(IReadOnlyList<YayoiFileError> errors)
        {
            Assert.That(errors, Has.Count.EqualTo(1), string.Join("\n", errors));
            return errors[0];
        }

        [Test]
        public void 得意先台帳_先頭ゼロと拡張文字()
        {
            var content = TestFiles.Sjis(
                Customer("0001", "㈱髙テスト商事", "ﾀｶﾃｽﾄｼｮｳｼﾞ", "架空県架空市１－２"),
                Customer("000002", "テスト工業,第二", "ﾃｽﾄｺｳｷﾞｮｳ"));
            var result = YayoiHanbaiReader.ReadCustomers(content);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var rows = result.Content!.Rows;
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].Code, Is.EqualTo("0001"));
            Assert.That(rows[0].Name, Is.EqualTo("㈱髙テスト商事"));
            Assert.That(rows[0].Kana, Is.EqualTo("ﾀｶﾃｽﾄｼｮｳｼﾞ"));
            Assert.That(rows[0].Address1, Is.EqualTo("架空県架空市１－２"));
            Assert.That(rows[0].LineNumber, Is.EqualTo(1));
            Assert.That(rows[0].Values["取引区分"], Is.EqualTo("1"));
            Assert.That(rows[0].Values.ContainsKey("空白"), Is.False);
            Assert.That(rows[1].Code, Is.EqualTo("000002"));
            Assert.That(rows[1].Name, Is.EqualTo("テスト工業,第二"));
            Assert.That(result.RecordCount, Is.EqualTo(2));
        }

        [Test]
        public void ハッシュはバイト列のSHA256で安定()
        {
            var content = TestFiles.Sjis(Customer("0001", "テスト商事"));
            var a = YayoiHanbaiReader.ReadCustomers(content);
            var b = YayoiHanbaiReader.ReadCustomers(content.ToArray());
            Assert.That(a.ContentHash, Is.EqualTo(b.ContentHash));
            Assert.That(a.ContentHash, Is.EqualTo(Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()));
            Assert.That(a.ContentHash, Has.Length.EqualTo(64));
            var other = YayoiHanbaiReader.ReadCustomers(TestFiles.Sjis(Customer("0001", "テスト商事 ")));
            Assert.That(other.ContentHash, Is.Not.EqualTo(a.ContentHash));
            //合格しなくてもハッシュは出す
            var bad = YayoiHanbaiReader.ReadCustomers(TestFiles.Sjis("a,b"));
            Assert.That(bad.IsAccepted, Is.False);
            Assert.That(bad.ContentHash, Has.Length.EqualTo(64));
        }

        [Test]
        public void 列数のずれ()
        {
            var content = TestFiles.Sjis(Customer("0001", "テスト商事"), Customer("0002", "テスト工業") + ",余分");
            var result = YayoiHanbaiReader.ReadCustomers(content);
            Assert.That(result.IsAccepted, Is.False);
            Assert.That(result.Content, Is.Null);
            var error = Single(result.Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.ColumnCountMismatch));
            Assert.That(error.LineNumber, Is.EqualTo(2));
            Assert.That(result.RecordCount, Is.EqualTo(2));
        }

        [Test]
        public void 必須の空()
        {
            var result = YayoiHanbaiReader.ReadCustomers(TestFiles.Sjis(Customer("0001", "テスト商事"), Customer("", "テスト工業")));
            var error = Single(result.Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.RequiredMissing));
            Assert.That(error.LineNumber, Is.EqualTo(2));
            Assert.That(error.ColumnNumber, Is.EqualTo(1));
            Assert.That(error.ColumnName, Is.EqualTo("得意先コード"));
        }

        [Test]
        public void 不正なバイトはエラー()
        {
            var good = TestFiles.Sjis(Customer("0001", "テスト商事"));
            //2 列目に 2 バイト文字の 1 バイト目だけ (0x82) を入れる
            var row = TestFiles.ShiftJis.GetBytes(Customer("0002", "X"));
            var index = Array.IndexOf(row, (byte)'X');
            row[index] = 0x82;
            var content = good.Concat(row).Concat(new byte[] { 0x0D, 0x0A }).ToArray();
            var error = Single(YayoiHanbaiReader.ReadCustomers(content).Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.InvalidEncoding));
            Assert.That(error.LineNumber, Is.EqualTo(2));
            Assert.That(error.ColumnNumber, Is.EqualTo(2));
        }

        [Test]
        public void UTF8のファイルはエラー()
        {
            var content = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes(Customer("0001", "テスト商事") + "\r\n")).ToArray();
            var error = Single(YayoiHanbaiReader.ReadCustomers(content).Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.InvalidEncoding));
            Assert.That(error.LineNumber, Is.EqualTo(1));
        }

        [Test]
        public void 外字はエラー()
        {
            //0xF040 は CP932 の外字 (私用領域) の先頭
            var row = TestFiles.ShiftJis.GetBytes(Customer("0001", "XY"));
            var index = Array.IndexOf(row, (byte)'X');
            row[index] = 0xF0;
            row[index + 1] = 0x40;
            var error = Single(YayoiHanbaiReader.ReadCustomers(row.Concat(new byte[] { 0x0D, 0x0A }).ToArray()).Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.UnrepresentableCharacter));
            Assert.That(error.ColumnNumber, Is.EqualTo(2));
        }

        [Test]
        public void 壊れた引用符()
        {
            var content = TestFiles.Sjis(Customer("0001", "テスト商事"), "\"0002,テスト");
            var error = Single(YayoiHanbaiReader.ReadCustomers(content).Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.InvalidCsv));
            Assert.That(error.LineNumber, Is.EqualTo(2));
        }

        [Test]
        public void 見出しの行を飛ばす()
        {
            var header = string.Join(",", YayoiHanbaiLayout.Hanbai27.Find(YayoiHanbaiRecordKind.Customer)!.Columns.Select(e => e.Name));
            var content = TestFiles.Sjis(header, Customer("0001", "テスト商事"));
            Assert.That(YayoiHanbaiReader.ReadCustomers(content).IsAccepted, Is.False);
            var result = YayoiHanbaiReader.ReadCustomers(content, options: new YayoiHanbaiReadOptions { HeaderRowCount = 1 });
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Content!.Rows[0].LineNumber, Is.EqualTo(2));
            Assert.That(result.RecordCount, Is.EqualTo(1));
        }

        [Test]
        public void 改行はLFだけでも読む_空の行は飛ばす()
        {
            var text = Customer("0001", "テスト商事") + "\n\n" + Customer("0002", "テスト工業") + "\n";
            var result = YayoiHanbaiReader.ReadCustomers(TestFiles.ShiftJis.GetBytes(text));
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Content!.Rows.Select(e => e.LineNumber), Is.EqualTo(new[] { 1, 3 }));
        }

        [Test]
        public void 商品台帳()
        {
            var row = TestFiles.Row(YayoiHanbaiRecordKind.Product, new Dictionary<string, string>
            {
                ["商品コード"] = "00100", ["商品名称"] = "テスト部品Ａ", ["規格・型番"] = "T-1", ["単位"] = "個", ["課税区分"] = "1",
                ["在庫管理"] = "1", ["在庫評価方法"] = "1", ["参照表示"] = "1", ["税抜上代"] = "1234.5678",
            });
            var result = YayoiHanbaiReader.ReadProducts(TestFiles.Sjis(row));
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var product = result.Content!.Rows[0];
            Assert.That(product.Code, Is.EqualTo("00100"));
            Assert.That(product.Name, Is.EqualTo("テスト部品Ａ"));
            Assert.That(product.ModelNumber, Is.EqualTo("T-1"));
            Assert.That(product.Unit, Is.EqualTo("個"));
            Assert.That(product.TaxCategory, Is.EqualTo(1));
            Assert.That(product.Values["税抜上代"], Is.EqualTo("1234.5678"));
        }

        [Test]
        public void 受注を伝票に束ねる()
        {
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("00000101", 1, "1000"),
                TestFiles.OrderRow("00000101", 2, "2000", new() { ["明細区分"] = "5", ["商品コード"] = "", ["商品名"] = "摘要の行" }),
                TestFiles.OrderRow("00000102", 1, "300", new() { ["伝票日付"] = "081202", ["納入期日"] = "081215" }));
            var result = YayoiHanbaiReader.ReadOrderLines(content);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var file = result.Content!;
            Assert.That(file.Lines, Has.Count.EqualTo(3));
            Assert.That(file.Slips, Has.Count.EqualTo(2));
            Assert.That(file.Slips[0].SlipNumber, Is.EqualTo("00000101"));
            Assert.That(file.Slips[0].Lines.Select(e => e.LineNo), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(file.Slips[0].TotalAmount, Is.EqualTo(3000m));
            Assert.That(file.TotalAmount, Is.EqualTo(3300m));
            var first = file.Lines[0];
            Assert.That(first.SlipDate, Is.EqualTo(new DateOnly(2026, 12, 1)));
            Assert.That(first.CustomerCode, Is.EqualTo("0001"));
            Assert.That(first.Quantity, Is.EqualTo(2m));
            Assert.That(first.UnitPrice, Is.EqualTo(500m));
            Assert.That(first.TaxCategory, Is.EqualTo(13));
            Assert.That(first.DeliveryDueDate, Is.EqualTo(new DateOnly(2026, 12, 10)));
            Assert.That(file.Lines[1].ProductName, Is.EqualTo("摘要の行"));
            //和暦 6 桁 (08 = 令和 8 年)
            Assert.That(file.Slips[1].SlipDate, Is.EqualTo(new DateOnly(2026, 12, 2)));
        }

        [Test]
        public void 和暦の年の読み方()
        {
            //項目一覧: 年 2 桁が 21–31 は平成、それ以外は令和
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1, over: new() { ["伝票日付"] = "310430", ["納入期日"] = "010501" }));
            var line = YayoiHanbaiReader.ReadOrderLines(content).Content!.Lines[0];
            Assert.That(line.SlipDate, Is.EqualTo(new DateOnly(2019, 4, 30)));
            Assert.That(line.DeliveryDueDate, Is.EqualTo(new DateOnly(2019, 5, 1)));
        }

        [Test]
        public void 未知の伝票区分と明細区分()
        {
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1, over: new() { ["伝票区分"] = "24" }),
                TestFiles.OrderRow("2", 1, over: new() { ["明細区分"] = "2" }));
            var errors = YayoiHanbaiReader.ReadOrderLines(content).Errors;
            Assert.That(errors, Has.Count.EqualTo(2), string.Join("\n", errors));
            Assert.That(errors[0].Kind, Is.EqualTo(YayoiFileErrorKind.UnknownSlipType));
            Assert.That(errors[0].LineNumber, Is.EqualTo(1));
            Assert.That(errors[0].ColumnNumber, Is.EqualTo(6));
            //返品 (2) は売上だけの明細区分
            Assert.That(errors[1].Kind, Is.EqualTo(YayoiFileErrorKind.UnknownLineType));
            Assert.That(errors[1].LineNumber, Is.EqualTo(2));
            Assert.That(errors[1].ColumnNumber, Is.EqualTo(15));
            Assert.That(YayoiHanbaiReader.ReadSalesLines(TestFiles.Sjis(TestFiles.SalesRow("2", 1, over: new() { ["明細区分"] = "2" }))).IsAccepted, Is.True);
        }

        [Test]
        public void 数値でない金額_日付でない日付()
        {
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1, "1,000"),
                TestFiles.OrderRow("2", 1, "１０００"),
                TestFiles.OrderRow("3", 1, over: new() { ["伝票日付"] = "20261301" }),
                TestFiles.OrderRow("4", 1, over: new() { ["行番号"] = "1.5" }));
            var errors = YayoiHanbaiReader.ReadOrderLines(content).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.LineNumber, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.InvalidNumber, 1, 26),
                (YayoiFileErrorKind.InvalidNumber, 2, 26),
                (YayoiFileErrorKind.InvalidDate, 3, 4),
                (YayoiFileErrorKind.InvalidNumber, 4, 14),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 数の形でも桁が多すぎる金額数量単価は数値でないエラー()
        {
            var tooMany = new string('9', 30);
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1, tooMany),
                TestFiles.OrderRow("2", 1, over: new() { ["数量"] = tooMany }),
                TestFiles.OrderRow("3", 1, over: new() { ["単価"] = "-" + tooMany }));
            var orders = YayoiHanbaiReader.ReadOrderLines(content);
            Assert.That(orders.Content, Is.Null);
            Assert.That(orders.Errors.Select(e => (e.Kind, e.LineNumber, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.InvalidNumber, 1, 26),
                (YayoiFileErrorKind.InvalidNumber, 2, 24),
                (YayoiFileErrorKind.InvalidNumber, 3, 25),
            }), string.Join("\n", orders.Errors));

            var sales = YayoiHanbaiReader.ReadSalesLines(TestFiles.Sjis(TestFiles.SalesRow("1", 1, tooMany)));
            Assert.That(sales.Errors.Single().Kind, Is.EqualTo(YayoiFileErrorKind.InvalidNumber));
        }

        [Test]
        public void 金額の合計が数の範囲を超えたら例外でなくエラー()
        {
            //1 つずつは decimal に入るが、足すとあふれる
            var big = "50000000000000000000000000000";
            var oneSlip = YayoiHanbaiReader.ReadOrderLines(TestFiles.Sjis(TestFiles.OrderRow("1", 1, big), TestFiles.OrderRow("1", 2, big)));
            Assert.That(oneSlip.Content, Is.Null);
            var error = oneSlip.Errors.Single();
            Assert.That((error.Kind, error.LineNumber, error.ColumnNumber), Is.EqualTo((YayoiFileErrorKind.InvalidNumber, (int?)2, (int?)26)));

            //伝票ごとには入るが、ファイル全体ではあふれる (売上も同じ)
            var twoSlips = YayoiHanbaiReader.ReadSalesLines(TestFiles.Sjis(TestFiles.SalesRow("1", 1, big), TestFiles.SalesRow("2", 1, big)));
            Assert.That(twoSlips.Content, Is.Null);
            Assert.That(twoSlips.Errors.Single().LineNumber, Is.EqualTo(2));

            //負の値で打ち消し合えば合計は入る
            var balanced = YayoiHanbaiReader.ReadOrderLines(TestFiles.Sjis(TestFiles.OrderRow("1", 1, big), TestFiles.OrderRow("1", 2, "-" + big)));
            Assert.That(balanced.IsAccepted, Is.True, string.Join("\n", balanced.Errors));
            Assert.That(balanced.Content!.TotalAmount, Is.EqualTo(0m));
        }

        [Test]
        public void 受注の行番号の飛び()
        {
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1),
                TestFiles.OrderRow("1", 3),
                TestFiles.OrderRow("2", 2));
            var errors = YayoiHanbaiReader.ReadOrderLines(content).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.LineNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.LineNumberGap, 2),
                (YayoiFileErrorKind.LineNumberGap, 3),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 受注の番号が離れて出る_伝票の項目の食い違い()
        {
            var content = TestFiles.Sjis(
                TestFiles.OrderRow("1", 1),
                TestFiles.OrderRow("2", 1),
                TestFiles.OrderRow("0001", 1),
                TestFiles.OrderRow("3", 1),
                TestFiles.OrderRow("3", 2, over: new() { ["得意先コード"] = "0002" }));
            var errors = YayoiHanbaiReader.ReadOrderLines(content).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.LineNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.DuplicateSlipNumber, 3),
                (YayoiFileErrorKind.InconsistentSlip, 5),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 通常の行の商品コードの空()
        {
            var error = Single(YayoiHanbaiReader.ReadOrderLines(TestFiles.Sjis(TestFiles.OrderRow("1", 1, over: new() { ["商品コード"] = "" }))).Errors);
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.RequiredMissing));
            Assert.That(error.ColumnNumber, Is.EqualTo(16));
        }

        [Test]
        public void 売上は同じ番号の別の伝票を分ける()
        {
            //同じ番号 00000005 の伝票が 2 枚 (行番号が 1 に戻る所が境目)
            var content = TestFiles.Sjis(
                TestFiles.SalesRow("00000005", 1, "100"),
                TestFiles.SalesRow("00000005", 2, "200"),
                TestFiles.SalesRow("00000005", 1, "300", new() { ["伝票日付"] = "20261202" }),
                TestFiles.SalesRow("", 1, "400"));
            var result = YayoiHanbaiReader.ReadSalesLines(content);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var slips = result.Content!.Slips!;
            Assert.That(slips, Has.Count.EqualTo(3));
            Assert.That(slips.Select(e => e.Lines.Count), Is.EqualTo(new[] { 2, 1, 1 }));
            Assert.That(slips[0].SlipNumber, Is.EqualTo(slips[1].SlipNumber));
            Assert.That(slips[0].TotalAmount, Is.EqualTo(300m));
            Assert.That(slips[2].SlipNumber, Is.EqualTo(""));
            Assert.That(result.Content.TotalAmount, Is.EqualTo(1000m));
        }

        [Test]
        public void 売上の境目が決まらなければ明細の並びのまま()
        {
            //行番号は続いているのに伝票の項目が変わる (境目が行番号から決まらない)
            var content = TestFiles.Sjis(
                TestFiles.SalesRow("00000005", 1),
                TestFiles.SalesRow("00000006", 2));
            var result = YayoiHanbaiReader.ReadSalesLines(content);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Content!.Slips, Is.Null);
            Assert.That(result.Content.Lines, Has.Count.EqualTo(2));
        }

        [Test]
        public void 売上の行番号の飛び()
        {
            var content = TestFiles.Sjis(TestFiles.SalesRow("1", 1), TestFiles.SalesRow("1", 3), TestFiles.SalesRow("2", 2));
            var errors = YayoiHanbaiReader.ReadSalesLines(content).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.LineNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.LineNumberGap, 2),
                (YayoiFileErrorKind.LineNumberGap, 3),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 売上のエクスポートのみの列を読む()
        {
            var content = TestFiles.Sjis(TestFiles.SalesRow("1", 1, over: new() { ["得意先略称"] = "テスト", ["TEL"] = "000-0000-0000" }));
            var line = YayoiHanbaiReader.ReadSalesLines(content).Content!.Lines[0];
            Assert.That(line.Values["得意先略称"], Is.EqualTo("テスト"));
            Assert.That(line.Values["TEL"], Is.EqualTo("000-0000-0000"));
        }

        [Test]
        public void エラーがあれば一部の行も返さない()
        {
            var content = TestFiles.Sjis(TestFiles.OrderRow("1", 1), TestFiles.OrderRow("2", 1, "x"));
            var result = YayoiHanbaiReader.ReadOrderLines(content);
            Assert.That(result.IsAccepted, Is.False);
            Assert.That(result.Content, Is.Null);
            Assert.That(result.RecordCount, Is.EqualTo(2));
        }
    }
}
