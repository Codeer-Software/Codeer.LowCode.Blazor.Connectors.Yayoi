using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>
    /// 組み込みのレイアウト (弥生販売 27) が項目一覧 (Import_Export.pdf) の番号と合っているか。
    /// 番号と項目名はテストに直接書いた (レイアウトの定義から写さない) ので、定義を書き換えたらここも項目一覧と突き合わせて直す。
    /// </summary>
    public class HanbaiLayoutTest
    {
        static YayoiHanbaiRecordLayout Layout(YayoiHanbaiRecordKind kind) => YayoiHanbaiLayout.Hanbai27.Find(kind)!;

        static void AssertColumn(YayoiHanbaiRecordKind kind, int number, string name, YayoiHanbaiValueType type, int? maxLength, bool required)
        {
            var column = Layout(kind).Columns[number - 1];
            Assert.Multiple(() =>
            {
                Assert.That(column.Number, Is.EqualTo(number));
                Assert.That(column.Name, Is.EqualTo(name), $"{kind} {number}");
                Assert.That(column.ValueType, Is.EqualTo(type), $"{kind} {number} {name}");
                Assert.That(column.MaxLength, Is.EqualTo(maxLength), $"{kind} {number} {name}");
                Assert.That(column.Required, Is.EqualTo(required), $"{kind} {number} {name}");
            });
        }

        [Test]
        public void 列の数()
        {
            Assert.That(Layout(YayoiHanbaiRecordKind.Customer).Columns, Has.Count.EqualTo(84));
            Assert.That(Layout(YayoiHanbaiRecordKind.Product).Columns, Has.Count.EqualTo(42));
            Assert.That(Layout(YayoiHanbaiRecordKind.OrderLine).Columns, Has.Count.EqualTo(51));
            Assert.That(Layout(YayoiHanbaiRecordKind.SalesLine).Columns, Has.Count.EqualTo(58));
        }

        [Test]
        public void 得意先台帳の列の位置_7から9ページ()
        {
            var k = YayoiHanbaiRecordKind.Customer;
            AssertColumn(k, 1, "得意先コード", YayoiHanbaiValueType.Text, 14, true);
            AssertColumn(k, 2, "得意先名称", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 3, "得意先フリガナ", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 12, "TEL", YayoiHanbaiValueType.Text, 16, false);
            AssertColumn(k, 23, "取引区分", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 25, "掛率", YayoiHanbaiValueType.Number, null, false);
            AssertColumn(k, 26, "請求先コード", YayoiHanbaiValueType.Text, 14, false);
            AssertColumn(k, 43, "出力方法", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 48, "Peppol ID", YayoiHanbaiValueType.Text, 135, false);
            AssertColumn(k, 61, "納品書送信先使用", YayoiHanbaiValueType.Number, 1, false);
            AssertColumn(k, 84, "領収証送信先CC4", YayoiHanbaiValueType.Text, 100, false);
        }

        [Test]
        public void 商品台帳の列の位置_21ページ()
        {
            var k = YayoiHanbaiRecordKind.Product;
            AssertColumn(k, 1, "商品コード", YayoiHanbaiValueType.Text, 14, true);
            AssertColumn(k, 2, "商品名称", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 7, "課税区分", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 18, "在庫評価方法", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 25, "税抜上代", YayoiHanbaiValueType.Number, 8, false);
            AssertColumn(k, 41, "参照表示", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 42, "発注連動", YayoiHanbaiValueType.Number, 1, false);
        }

        [Test]
        public void 受注明細の列の位置_40から41ページ()
        {
            var k = YayoiHanbaiRecordKind.OrderLine;
            AssertColumn(k, 1, "削除マーク", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 4, "伝票日付", YayoiHanbaiValueType.Date, 8, true);
            AssertColumn(k, 5, "伝票番号", YayoiHanbaiValueType.Number, 8, true);
            AssertColumn(k, 6, "伝票区分", YayoiHanbaiValueType.Number, 2, true);
            AssertColumn(k, 11, "得意先コード", YayoiHanbaiValueType.Text, 14, true);
            AssertColumn(k, 14, "行番号", YayoiHanbaiValueType.Number, 3, true);
            AssertColumn(k, 15, "明細区分", YayoiHanbaiValueType.Number, 2, true);
            AssertColumn(k, 16, "商品コード", YayoiHanbaiValueType.Text, 14, true);
            AssertColumn(k, 17, "空白", YayoiHanbaiValueType.Blank, null, false);
            AssertColumn(k, 18, "商品名", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 19, "課税区分", YayoiHanbaiValueType.Number, 2, true);
            AssertColumn(k, 24, "数量", YayoiHanbaiValueType.Number, 7, false);
            AssertColumn(k, 25, "単価", YayoiHanbaiValueType.Number, 8, false);
            AssertColumn(k, 26, "金額", YayoiHanbaiValueType.Number, 9, false);
            AssertColumn(k, 31, "備考", YayoiHanbaiValueType.Text, 28, false);
            AssertColumn(k, 32, "納入期日", YayoiHanbaiValueType.Date, 8, true);
            AssertColumn(k, 39, "得意先名称", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 44, "発注連動", YayoiHanbaiValueType.Number, 1, false);
            AssertColumn(k, 51, "予備7", YayoiHanbaiValueType.Blank, null, false);
            Assert.That(Layout(k).SlipTypeCode, Is.EqualTo(21));
            Assert.That(Layout(k).LineTypeCodes, Is.EquivalentTo(new[] { 0, 1, 3, 4, 5, 6, 9, 99 }));
            Assert.That(Layout(k).CanWrite, Is.True);
        }

        [Test]
        public void 売上明細の列の位置_43から44ページ()
        {
            var k = YayoiHanbaiRecordKind.SalesLine;
            AssertColumn(k, 2, "締めフラグ", YayoiHanbaiValueType.Number, 1, true);
            AssertColumn(k, 5, "伝票番号", YayoiHanbaiValueType.Number, 8, false);
            AssertColumn(k, 6, "伝票区分", YayoiHanbaiValueType.Number, 2, true);
            AssertColumn(k, 17, "入金区分コード", YayoiHanbaiValueType.Number, 3, false);
            AssertColumn(k, 18, "商品名/入金内容", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 26, "金額", YayoiHanbaiValueType.Number, 9, false);
            AssertColumn(k, 27, "回収予定日", YayoiHanbaiValueType.Date, 8, false);
            AssertColumn(k, 37, "納入期日", YayoiHanbaiValueType.Date, 8, false);
            AssertColumn(k, 39, "伝票区分", YayoiHanbaiValueType.Text, 2, false);
            AssertColumn(k, 40, "得意先名称", YayoiHanbaiValueType.Text, 80, false);
            AssertColumn(k, 52, "予備10", YayoiHanbaiValueType.Blank, null, false);
            AssertColumn(k, 58, "FAX", YayoiHanbaiValueType.Text, 16, false);
            var layout = Layout(k);
            Assert.That(layout.Columns[38].Key, Is.EqualTo("伝票区分(39)"));
            Assert.That(layout.Columns.Where(e => e.ExportOnly).Select(e => e.Number), Is.EqualTo(new[] { 53, 54, 55, 56, 57, 58 }));
            Assert.That(layout.SlipTypeCode, Is.EqualTo(24));
            Assert.That(layout.LineTypeCodes, Does.Contain(2));
        }

        [Test]
        public void 未確認の印()
        {
            var marked = YayoiHanbaiLayout.Hanbai27.Records
                .SelectMany(r => r.Columns.Where(c => c.Unverified != null).Select(c => $"{r.Kind}:{c.Number}"))
                .ToList();
            Assert.That(marked, Is.EquivalentTo(new[]
            {
                "Customer:25", "Customer:44", "Customer:45", "Customer:46", "Customer:47",
                "Product:4", "OrderLine:33", "SalesLine:39",
            }));
            Assert.That(YayoiHanbaiLayout.Hanbai27.Records.All(e => e.Unverified != null), Is.True);
        }

        [Test]
        public void 定義の誤りは例外()
        {
            var ok = new YayoiHanbaiColumn(1, "得意先コード", YayoiHanbaiValueType.Text, 14);
            //番号の抜け
            Assert.Throws<ArgumentException>(() => new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.Customer, "x",
                [ok, new YayoiHanbaiColumn(3, "名称", YayoiHanbaiValueType.Text)], true, false));
            //同じキー
            Assert.Throws<ArgumentException>(() => new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.Customer, "x",
                [ok, new YayoiHanbaiColumn(2, "得意先コード", YayoiHanbaiValueType.Text)], true, false));
            //要る列が無い
            Assert.Throws<ArgumentException>(() => new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.Product, "x", [ok], true, false));
            //伝票で伝票区分の値が無い
            Assert.Throws<ArgumentException>(() => new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.OrderLine, "x",
                YayoiHanbaiLayout.Hanbai27.Find(YayoiHanbaiRecordKind.OrderLine)!.Columns, true, true, slipTypeCode: null, lineTypeCodes: [1]));
            //種類の重複
            var customer = YayoiHanbaiLayout.Hanbai27.Find(YayoiHanbaiRecordKind.Customer)!;
            Assert.Throws<ArgumentException>(() => new YayoiHanbaiLayout("x", [customer, customer]));
        }

        [Test]
        public void 別の版の定義を渡せる()
        {
            //列の並びが違う版を作り物で定義する (コードと名称の順を入れ替え、列を 1 つ足す)
            var layout = new YayoiHanbaiLayout("作り物の版",
            [
                new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.Customer, "得意先台帳",
                [
                    new YayoiHanbaiColumn(1, "得意先名称", YayoiHanbaiValueType.Text, 80),
                    new YayoiHanbaiColumn(2, "得意先コード", YayoiHanbaiValueType.Text, 14, required: true),
                    new YayoiHanbaiColumn(3, "新しい項目", YayoiHanbaiValueType.Text, 10),
                ], canRead: true, canWrite: false),
            ]);
            var result = YayoiHanbaiReader.ReadCustomers(TestFiles.Sjis("テスト商事,0001,X"), layout);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Content!.Rows[0].Code, Is.EqualTo("0001"));
            Assert.That(result.Content.Rows[0].Name, Is.EqualTo("テスト商事"));
            Assert.That(result.Content.Rows[0].Values["新しい項目"], Is.EqualTo("X"));
            //受注の定義の無い版では受注を読めない・書けない
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiReader.ReadOrderLines([], layout));
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteOrders([], layout));
        }

        [Test]
        public void 書けない定義では書かない()
        {
            var order = YayoiHanbaiLayout.Hanbai27.Find(YayoiHanbaiRecordKind.OrderLine)!;
            var readOnly = new YayoiHanbaiLayout("出力だけ",
            [
                new YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind.OrderLine, order.Title, order.Columns, canRead: true, canWrite: false,
                    slipTypeCode: 21, lineTypeCodes: order.LineTypeCodes),
            ]);
            Assert.Throws<NotSupportedException>(() => YayoiHanbaiWriter.WriteOrders([], readOnly));
            Assert.That(YayoiHanbaiReader.ReadOrderLines(TestFiles.Sjis(TestFiles.OrderRow("1", 1)), readOnly).IsAccepted, Is.True);
        }
    }
}
