using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>売上伝票・得意先台帳・商品台帳の取り込みファイルを書く。会社名・商品名は作り物。</summary>
    public class HanbaiWriteMoreTest
    {
        // ---------------------------------------------------------------- 売上伝票

        static YayoiHanbaiSaleLine SaleLine(string product = "00A01", decimal? quantity = 1, decimal? price = 1000, decimal? amount = 1000, int lineType = 1)
            => new() { LineType = lineType, ProductCode = product, ProductName = "テスト部品", TaxCategory = 13, Unit = "個", Quantity = quantity, UnitPrice = price, Amount = amount };

        static YayoiHanbaiSale Sale(string? number, YayoiHanbaiSaleLine[]? lines = null, int tradeType = 1, DateOnly? collection = null,
            IReadOnlyDictionary<string, string>? values = null, string customer = "0001") => new()
            {
                SlipNumber = number,
                SlipDate = new DateOnly(2026, 12, 1),
                ClosingFlag = 1,
                CustomerCode = customer,
                TradeType = tradeType,
                TaxTransfer = 1,
                AmountRounding = 1,
                TaxRounding = 1,
                CollectionDueDate = collection,
                DeliveryDueDate = new DateOnly(2026, 12, 10),
                CustomerName = "㈱髙テスト商事",
                Values = values,
                Lines = lines ?? [SaleLine()],
            };

        static string Errors(YayoiHanbaiWriteResult result) => string.Join("\n", result.Errors);

        [Test]
        public void 売上の列の位置_項目一覧43から44ページ()
        {
            var result = YayoiHanbaiWriter.WriteSales([Sale("00000123", [SaleLine("00A01", 2, 1500, 3000), SaleLine("00B02", 3, 100, 300, lineType: 2)])]);
            Assert.That(result.IsAccepted, Is.True, Errors(result));
            var rows = TestFiles.ReadCsv(result.Content!, TestFiles.ShiftJis);
            Assert.That(rows, Has.Count.EqualTo(2));
            var r = rows[0];
            Assert.That(r, Has.Count.EqualTo(58));
            string C(int no) => r[no - 1];
            Assert.Multiple(() =>
            {
                Assert.That(C(1), Is.EqualTo("1"), "削除マーク");
                Assert.That(C(2), Is.EqualTo("1"), "締めフラグ");
                Assert.That(C(4), Is.EqualTo("20261201"), "伝票日付");
                Assert.That(C(5), Is.EqualTo("00000123"), "伝票番号");
                Assert.That(C(6), Is.EqualTo("24"), "伝票区分");
                Assert.That(C(7), Is.EqualTo("1"), "取引区分");
                Assert.That(C(11), Is.EqualTo("0001"), "得意先コード");
                Assert.That(C(14), Is.EqualTo("1"), "行番号");
                Assert.That(C(15), Is.EqualTo("1"), "明細区分");
                Assert.That(C(16), Is.EqualTo("00A01"), "商品コード");
                Assert.That(C(17), Is.EqualTo(""), "入金区分コード (取り込みでは空)");
                Assert.That(C(18), Is.EqualTo("テスト部品"), "商品名/入金内容");
                Assert.That(C(19), Is.EqualTo("13"), "課税区分");
                Assert.That(C(24), Is.EqualTo("2"), "数量");
                Assert.That(C(25), Is.EqualTo("1500"), "単価");
                Assert.That(C(26), Is.EqualTo("3000"), "金額");
                Assert.That(C(27), Is.EqualTo(""), "回収予定日");
                Assert.That(C(37), Is.EqualTo("20261210"), "納入期日");
                Assert.That(C(40), Is.EqualTo("㈱髙テスト商事"), "得意先名称");
                Assert.That(r.Skip(52), Is.All.Empty, "53–58 はエクスポートのみ");
                Assert.That(rows[1][14 - 1], Is.EqualTo("2"), "2 行目の行番号");
                Assert.That(rows[1][15 - 1], Is.EqualTo("2"), "返品は売上の明細区分");
            });
            Assert.That((result.SlipCount, result.LineCount, result.TotalAmount), Is.EqualTo((1, 2, 3300m)));
        }

        [Test]
        public void 売上を書いて読む()
        {
            var written = YayoiHanbaiWriter.WriteSales([Sale("1", [SaleLine(), SaleLine("ZZ", null, null, null, lineType: 5)]), Sale("2", [SaleLine("00B02", 3, 200, 600)])]);
            Assert.That(written.IsAccepted, Is.True, Errors(written));
            var read = YayoiHanbaiReader.ReadSalesLines(written.Content!);
            Assert.That(read.IsAccepted, Is.True, string.Join("\n", read.Errors));
            Assert.That(read.ContentHash, Is.EqualTo(written.ContentHash));
            var file = read.Content!;
            Assert.That(file.Slips!.Select(e => e.SlipNumber), Is.EqualTo(new[] { "1", "2" }));
            Assert.That(file.Slips![0].Lines.Select(e => e.LineType), Is.EqualTo(new[] { 1, 5 }));
            Assert.That(file.Lines[0].ProductName, Is.EqualTo("テスト部品"));
            Assert.That(file.TotalAmount, Is.EqualTo(written.TotalAmount));
        }

        [Test]
        public void 売上は同じ番号も空の番号も受け付ける()
        {
            //弥生販売は売上の同じ番号を登録できる (二度取り込むと二重になる)。このライブラリは止めない
            var result = YayoiHanbaiWriter.WriteSales([Sale("1"), Sale("00000001"), Sale(null), Sale("")]);
            Assert.That(result.IsAccepted, Is.True, Errors(result));
            Assert.That(result.SlipCount, Is.EqualTo(4));

            var errors = YayoiHanbaiWriter.WriteSales([Sale("123456789"), Sale("A1")]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.TooLong, 0, 5),
                (YayoiFileErrorKind.InvalidNumber, 1, 5),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 回収予定日は都度請求のときだけ()
        {
            var ng = YayoiHanbaiWriter.WriteSales([Sale("1", tradeType: 1, collection: new DateOnly(2026, 12, 31))]);
            var error = ng.Errors.Single();
            Assert.That((error.Kind, error.SourceIndex, error.ColumnNumber), Is.EqualTo((YayoiFileErrorKind.InvalidValue, (int?)0, (int?)27)));

            var ok = YayoiHanbaiWriter.WriteSales([Sale("1", tradeType: 4, collection: new DateOnly(2026, 12, 31))]);
            Assert.That(ok.IsAccepted, Is.True, Errors(ok));
            Assert.That(TestFiles.ReadCsv(ok.Content!, TestFiles.ShiftJis)[0][27 - 1], Is.EqualTo("20261231"));
        }

        [Test]
        public void 入金区分コードとプロパティの列はValuesで指定できない()
        {
            var errors = YayoiHanbaiWriter.WriteSales(
            [
                Sale("1", values: new Dictionary<string, string> { ["入金区分コード"] = "101" }),
                Sale("2", values: new Dictionary<string, string> { ["締めフラグ"] = "2" }),
                Sale("3", values: new Dictionary<string, string> { ["得意先略称"] = "略称" }),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.InvalidValue, 0),
                (YayoiFileErrorKind.InvalidValue, 1),
                (YayoiFileErrorKind.InvalidValue, 2),
            }), string.Join("\n", errors));
            Assert.That(errors[0].Message, Does.Contain("must be empty on import"));

            var ok = YayoiHanbaiWriter.WriteSales([Sale("1", values: new Dictionary<string, string> { ["入金区分コード"] = "", ["プロジェクト主コード"] = "P01" })]);
            Assert.That(ok.IsAccepted, Is.True, Errors(ok));
            Assert.That(TestFiles.ReadCsv(ok.Content!, TestFiles.ShiftJis)[0][41 - 1], Is.EqualTo("P01"));
        }

        [Test]
        public void 売上の小数は数量小数桁と単価小数桁まで()
        {
            //空は 0 として取り込まれる (項目一覧 44 ページ)
            var errors = YayoiHanbaiWriter.WriteSales(
            [
                Sale("1", [SaleLine(quantity: 1.5m, amount: 1500)]),
                Sale("2", [SaleLine(price: 1.25m, amount: 1)], values: new Dictionary<string, string> { ["単価小数桁"] = "1" }),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.InvalidNumber, 0, 24),
                (YayoiFileErrorKind.InvalidNumber, 1, 25),
            }), string.Join("\n", errors));

            var ok = YayoiHanbaiWriter.WriteSales(
            [
                Sale("1", [SaleLine(quantity: 1.5m, price: 1.25m, amount: 2)], values: new Dictionary<string, string> { ["数量小数桁"] = "1", ["単価小数桁"] = "2" }),
                //明細の行の Values が伝票の Values より優先
                Sale("2", [new YayoiHanbaiSaleLine { LineType = 1, ProductCode = "A", TaxCategory = 13, Quantity = 0.25m, Values = new Dictionary<string, string> { ["数量小数桁"] = "2" } }]),
            ]);
            Assert.That(ok.IsAccepted, Is.True, Errors(ok));
        }

        [Test]
        public void 売上の必須と明細区分()
        {
            var errors = YayoiHanbaiWriter.WriteSales(
            [
                Sale("1", customer: ""),
                Sale("2", []),
                Sale("3", [SaleLine(lineType: 7)]),
                Sale("4", [new YayoiHanbaiSaleLine { LineType = 1, ProductCode = "", TaxCategory = 13 }]),
            ]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.RequiredMissing, 0, 11),
                (YayoiFileErrorKind.NoLines, 1, null),
                (YayoiFileErrorKind.UnknownLineType, 2, 15),
                (YayoiFileErrorKind.RequiredMissing, 3, 16),
            }), string.Join("\n", errors));
        }

        // ---------------------------------------------------------------- 得意先台帳

        //取り込みで必須の区分 (項目一覧 7–9 ページの「必須」)
        static readonly Dictionary<string, string> CustomerRequired = new()
        {
            ["取引区分"] = "1", ["単価種類"] = "1", ["税転嫁"] = "1", ["回収サイクル"] = "1", ["手数料負担区分"] = "1",
            ["金額端数処理"] = "1", ["税端数処理"] = "1", ["参照表示"] = "0", ["出力方法"] = "1",
        };

        static YayoiHanbaiCustomerEntry Customer(string code, IReadOnlyDictionary<string, string>? values = null) => new()
        {
            Code = code,
            Name = "㈱髙テスト商事",
            Kana = "テストショウジ",
            ShortName = "テスト",
            PostalCode = "000-0000",
            Address1 = "架空県架空市1-2-3",
            Tel = "00-0000-0000",
            BillingCustomerCode = "0009",
            Values = values ?? CustomerRequired,
        };

        [Test]
        public void 得意先の列の位置_項目一覧7から9ページ()
        {
            var result = YayoiHanbaiWriter.WriteCustomers([Customer("00012"), Customer("0002")]);
            Assert.That(result.IsAccepted, Is.True, Errors(result));
            var rows = TestFiles.ReadCsv(result.Content!, TestFiles.ShiftJis);
            Assert.That(rows, Has.Count.EqualTo(2));
            var r = rows[0];
            Assert.That(r, Has.Count.EqualTo(84));
            string C(int no) => r[no - 1];
            Assert.Multiple(() =>
            {
                Assert.That(C(1), Is.EqualTo("00012"), "得意先コード (先頭のゼロを残す)");
                Assert.That(C(2), Is.EqualTo("㈱髙テスト商事"), "得意先名称");
                Assert.That(C(3), Is.EqualTo("テストショウジ"), "得意先フリガナ");
                Assert.That(C(4), Is.EqualTo("テスト"), "得意先略称");
                Assert.That(C(5), Is.EqualTo("000-0000"), "郵便番号");
                Assert.That(C(6), Is.EqualTo("架空県架空市1-2-3"), "住所1");
                Assert.That(C(12), Is.EqualTo("00-0000-0000"), "TEL");
                Assert.That(C(23), Is.EqualTo("1"), "取引区分");
                Assert.That(C(26), Is.EqualTo("0009"), "請求先コード");
                Assert.That(C(41), Is.EqualTo("0"), "参照表示");
            });
            Assert.That((result.SlipCount, result.LineCount, result.TotalAmount), Is.EqualTo((0, 2, 0m)));

            var read = YayoiHanbaiReader.ReadCustomers(result.Content!);
            Assert.That(read.IsAccepted, Is.True, string.Join("\n", read.Errors));
            Assert.That(read.Content!.Rows.Select(e => (e.Code, e.Name, e.BillingCustomerCode)), Is.EqualTo(new[] { ("00012", "㈱髙テスト商事", "0009"), ("0002", "㈱髙テスト商事", "0009") }));
            Assert.That(read.ContentHash, Is.EqualTo(result.ContentHash));
        }

        [Test]
        public void 得意先の必須の区分が空ならエラー()
        {
            var errors = YayoiHanbaiWriter.WriteCustomers([Customer("0001", new Dictionary<string, string>())]).Errors;
            Assert.That(errors.Select(e => e.Kind), Is.All.EqualTo(YayoiFileErrorKind.RequiredMissing));
            Assert.That(errors.Select(e => e.ColumnNumber), Is.EqualTo(new int?[] { 23, 24, 28, 30, 32, 35, 36, 41, 43 }), string.Join("\n", errors));
            Assert.That(errors.Select(e => e.LineNumber), Is.All.EqualTo(1));
        }

        [Test]
        public void 台帳のコードの重複と空と桁()
        {
            var errors = YayoiHanbaiWriter.WriteCustomers([Customer("0001"), Customer("0001"), Customer("1"), Customer(""), Customer("123456789012345")]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.DuplicateCode, 1, 1),
                (YayoiFileErrorKind.RequiredMissing, 3, 1),
                (YayoiFileErrorKind.TooLong, 4, 1),
            }), string.Join("\n", errors));

            var products = YayoiHanbaiWriter.WriteProducts([Product("A"), Product("A")]).Errors;
            Assert.That(products.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[] { (YayoiFileErrorKind.DuplicateCode, 1, 1) }));
        }

        [Test]
        public void 台帳のValuesでプロパティの列と無い列は指定できない()
        {
            var values = new Dictionary<string, string>(CustomerRequired) { ["得意先名称"] = "別名", ["無い列"] = "1" };
            var errors = YayoiHanbaiWriter.WriteCustomers([Customer("0001", values)]).Errors;
            Assert.That(errors.Select(e => e.Kind), Is.EqualTo(new[] { YayoiFileErrorKind.InvalidValue, YayoiFileErrorKind.InvalidValue }), string.Join("\n", errors));

            var ok = YayoiHanbaiWriter.WriteCustomers([Customer("0001", new Dictionary<string, string>(CustomerRequired) { ["メモ欄"] = "メモ, \"引用\"" })]);
            Assert.That(ok.IsAccepted, Is.True, Errors(ok));
            Assert.That(TestFiles.ReadCsv(ok.Content!, TestFiles.ShiftJis)[0][38 - 1], Is.EqualTo("メモ, \"引用\""));
        }

        // ---------------------------------------------------------------- 商品台帳

        static readonly Dictionary<string, string> ProductRequired = new() { ["在庫管理"] = "1", ["在庫評価方法"] = "1", ["参照表示"] = "0" };

        static YayoiHanbaiProductEntry Product(string code, int? taxCategory = 1, IReadOnlyDictionary<string, string>? values = null) => new()
        {
            Code = code,
            Name = "テスト部品",
            Kana = "テストブヒン",
            ModelNumber = "T-100",
            Unit = "個",
            TaxCategory = taxCategory,
            Values = values ?? ProductRequired,
        };

        [Test]
        public void 商品の列の位置_項目一覧21ページ()
        {
            var result = YayoiHanbaiWriter.WriteProducts([Product("00A01")]);
            Assert.That(result.IsAccepted, Is.True, Errors(result));
            var r = TestFiles.ReadCsv(result.Content!, TestFiles.ShiftJis).Single();
            Assert.That(r, Has.Count.EqualTo(42));
            string C(int no) => r[no - 1];
            Assert.Multiple(() =>
            {
                Assert.That(C(1), Is.EqualTo("00A01"), "商品コード");
                Assert.That(C(2), Is.EqualTo("テスト部品"), "商品名称");
                Assert.That(C(3), Is.EqualTo("テストブヒン"), "商品フリガナ");
                Assert.That(C(4), Is.EqualTo("T-100"), "規格・型番");
                Assert.That(C(5), Is.EqualTo("個"), "単位");
                Assert.That(C(7), Is.EqualTo("1"), "課税区分");
                Assert.That(C(8), Is.EqualTo("1"), "在庫管理");
                Assert.That(C(18), Is.EqualTo("1"), "在庫評価方法");
                Assert.That(C(41), Is.EqualTo("0"), "参照表示");
            });
            Assert.That((result.SlipCount, result.LineCount), Is.EqualTo((0, 1)));

            var read = YayoiHanbaiReader.ReadProducts(result.Content!);
            Assert.That(read.IsAccepted, Is.True, string.Join("\n", read.Errors));
            var product = read.Content!.Rows.Single();
            Assert.That((product.Code, product.Name, product.ModelNumber, product.TaxCategory), Is.EqualTo(("00A01", "テスト部品", "T-100", (int?)1)));
        }

        [Test]
        public void 商品の必須が空ならエラー()
        {
            var errors = YayoiHanbaiWriter.WriteProducts([Product("A", taxCategory: null, values: new Dictionary<string, string>())]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?)[]
            {
                (YayoiFileErrorKind.RequiredMissing, 7),
                (YayoiFileErrorKind.RequiredMissing, 8),
                (YayoiFileErrorKind.RequiredMissing, 18),
                (YayoiFileErrorKind.RequiredMissing, 41),
            }), string.Join("\n", errors));
            //課税区分は 1 桁
            Assert.That(YayoiHanbaiWriter.WriteProducts([Product("A", taxCategory: 13)]).Errors.Single().ColumnNumber, Is.EqualTo(7));
        }

        [Test]
        public void 書けないレイアウトは例外()
        {
            var hanbai = YayoiHanbaiLayout.Hanbai27;
            var readOnly = new YayoiHanbaiLayout("読むだけ", hanbai.Records.Select(e => new YayoiHanbaiRecordLayout(e.Kind, e.Title, e.Columns, canRead: true, canWrite: false, e.SlipTypeCode, e.LineTypeCodes)));
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteSales([Sale("1")], readOnly));
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteCustomers([Customer("1")], readOnly));
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteProducts([Product("1")], readOnly));
            var none = new YayoiHanbaiLayout("空", []);
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteProducts([Product("1")], none));
        }
    }
}
