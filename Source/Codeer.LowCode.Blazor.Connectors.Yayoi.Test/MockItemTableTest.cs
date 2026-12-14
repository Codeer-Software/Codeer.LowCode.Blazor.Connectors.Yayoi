using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>
    /// 明細の表 (invoice_items など。親の items を 1 行ずつに開いた読み取り専用の表)。
    /// 一覧の要素に明細が入る / 入らない (資料から決まらない) の両側で同じ結果になることを確かめる。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockItemTableTest
    {
        MockHarness _h = null!;

        [TearDown]
        public async Task TearDown()
        {
            if (_h != null) await _h.DisposeAsync();
        }

        async Task StartAsync(bool listIncludesItems, string? connectionString = null, Action<Misoca.Mock.MockMisoca>? editMock = null)
            => _h = await MockHarness.StartAsync(connectionString, m =>
            {
                m.Behavior.ListIncludesItems = listIncludesItems;
                editMock?.Invoke(m);
            });

        async Task<List<ModuleData>> ListAsync(MatchConditionBase? condition = null, string module = "InvoiceLine")
            => (await _h.IO.GetListAsync(new SearchCondition(module) { Condition = condition ?? MultiMatchCondition.And() }, 0)).Items;

        static string? Text(ModuleData data, string name) => Field<TextFieldData>(data, name)?.Value;

        static decimal? Num(ModuleData data, string name) => Field<NumberFieldData>(data, name)?.Value;

        [TestCase(true)]
        [TestCase(false)]
        public async Task 見える請求書の明細を親の順と明細の順で読む(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var rows = (await ListAsync()).OrderBy(Id, StringComparer.Ordinal).ToList();

            //5005 はごみ箱、5004 は明細なし
            Assert.That(rows.Select(Id), Is.EqualTo(new[] { "5001:1", "5002:1", "5002:2", "5003:1" }));
            Assert.That(rows.Select(e => Field<LinkFieldData>(e, "Invoice")!.Value), Is.EqualTo(new[] { "5001", "5002", "5002", "5003" }));
            Assert.That(rows.Select(e => Num(e, "LineNumber")), Is.EqualTo(new decimal?[] { 1, 1, 2, 1 }));
            var work = rows[2];
            Assert.That((Text(work, "Name"), Num(work, "Quantity"), Num(work, "UnitPrice"), Num(work, "Price"), Text(work, "TaxType")),
                Is.EqualTo(("作業費", (decimal?)3.5m, (decimal?)8000m, (decimal?)28000m, "STANDARD_TAX_10")));
            //リンク越しの項目 (親の列)
            Assert.That(Text(work, "Invoice.InvoiceNumber"), Is.EqualTo("INV-0002"));

            //リンク (請求書) の結合は ID で読む。一覧に明細が無ければ、見える親を 1 件ずつ読み直す (要求が増える)
            Assert.That(_h.ListReads("invoices"), Has.Count.EqualTo(1));
            var joins = new[] { "/api/v3/invoice/5001", "/api/v3/invoice/5002", "/api/v3/invoice/5003" };
            var expected = listIncludesItems ? joins : joins.Concat(new[] { "/api/v3/invoice/5001", "/api/v3/invoice/5002", "/api/v3/invoice/5003", "/api/v3/invoice/5004" });
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path), Is.EquivalentTo(expected));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 親のIDの一致はその親だけをIDで読む(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var byParent = await ListAsync(Match("Invoice.Value", MatchComparison.Equal, "5002"));
            var byParents = await ListAsync(MultiMatchCondition.Or(Match("Invoice.Value", MatchComparison.Equal, "5001"), Match("Invoice.Value", MatchComparison.Equal, "5005")));

            Assert.That(byParent.Select(Id), Is.EquivalentTo(new[] { "5002:1", "5002:2" }));
            Assert.That(byParents.Select(Id), Is.EqualTo(new[] { "5001:1" }), "ごみ箱の親の明細は出ない");
            Assert.That(_h.ListReads("invoices"), Is.Empty);
            //親を ID で読む (5002・5001・5005) のと、リンクの結合 (5002・5001)
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path), Is.EquivalentTo(new[] { "/api/v3/invoice/5002", "/api/v3/invoice/5002", "/api/v3/invoice/5001", "/api/v3/invoice/5005", "/api/v3/invoice/5001" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 明細のIDの一致はその親だけを読み条件を当て直す(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var one = await ListAsync(Match("Id.Value", MatchComparison.Equal, "5002:2"));
            var none = await ListAsync(Match("Id.Value", MatchComparison.Equal, "5002:9"));
            var malformed = await ListAsync(Match("Id.Value", MatchComparison.Equal, "5002"));

            Assert.That(one.Select(Id), Is.EqualTo(new[] { "5002:2" }));
            Assert.That(Text(one[0], "Name"), Is.EqualTo("作業費"));
            Assert.That(none, Is.Empty);
            Assert.That(malformed, Is.Empty);
            //親を ID で読む (one・none) のと、one のリンクの結合。形の違う ID は何も読まない
            Assert.That(_h.ApiRequests.Select(e => e.Method + " " + e.Path), Is.EqualTo(new[] { "GET /api/v3/invoice/5002", "GET /api/v3/invoice/5002", "GET /api/v3/invoice/5002" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ほかの条件と並びと件数は開いた後の行に当てる(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var filtered = await ListAsync(Match("Name.Value", MatchComparison.Like, "保守"));
            var sorted = (await _h.IO.GetListAsync(new SearchCondition("InvoiceLine")
            {
                Condition = MultiMatchCondition.And(),
                SortConditions = { new SortCondition { Variable = "Price.Value" } },
                LimitCount = 2,
            }, 0));

            Assert.That(filtered.Select(Id), Is.EquivalentTo(new[] { "5001:1", "5002:1" }));
            Assert.That(sorted.Items.Select(Id), Is.EqualTo(new[] { "5003:1", "5002:2" }), "金額の昇順の先頭 2 行");
            Assert.That(sorted.TotalCount, Is.EqualTo(4));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 開いた明細の行もMaxRowsを超えたらエラー(bool listIncludesItems)
        {
            //見える親は 4 件、明細は 4 + 3 = 7 行
            await StartAsync(listIncludesItems, "AccessToken=" + MockHarness.WriteToken + ";MaxRows=5", m =>
                m.SetValue("invoices", 5004, "items", new JsonArray(
                    new JsonObject { ["name"] = "a", ["quantity"] = 1, ["unit_price"] = 1, ["price"] = 1, ["tax_type"] = "STANDARD_TAX_10" },
                    new JsonObject { ["name"] = "b", ["quantity"] = 1, ["unit_price"] = 1, ["price"] = 1, ["tax_type"] = "STANDARD_TAX_10" },
                    new JsonObject { ["name"] = "c", ["quantity"] = 1, ["unit_price"] = 1, ["price"] = 1, ["tax_type"] = "STANDARD_TAX_10" })));

            var ex = Assert.ThrowsAsync<MisocaException>(() => ListAsync())!;
            Assert.That(ex.Message, Does.Contain("more than 5 rows").And.Contain("MaxRows"));
            //請求書の一覧は 4 件なので読める
            Assert.That((await ListAsync(module: "Invoice")).Count, Is.EqualTo(4));
        }

        static string?[] LineNames(ModuleData invoice) => Field<ListFieldData>(invoice, "Items")!.Children.Select(e => Text(e, "Name")).ToArray();

        [TestCase(true)]
        [TestCase(false)]
        public async Task 親の表の一覧の明細の列は一覧の要素に明細が無くても読める(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var rows = await ListAsync(module: "Invoice");

            Assert.That(rows.Select(Id), Is.EquivalentTo(new[] { "5001", "5002", "5003", "5004" }));
            Assert.That(LineNames(rows.Single(e => Id(e) == "5002")), Is.EqualTo(new[] { "保守サービス (月額)", "作業費" }));
            Assert.That(LineNames(rows.Single(e => Id(e) == "5001")), Has.Length.EqualTo(1));
            Assert.That(LineNames(rows.Single(e => Id(e) == "5004")), Is.Empty, "明細なし");
            //一覧に明細が無ければ、返す行を 1 件ずつ読み直す
            var expected = listIncludesItems ? Array.Empty<string>() : new[] { "/api/v3/invoice/5001", "/api/v3/invoice/5002", "/api/v3/invoice/5003", "/api/v3/invoice/5004" };
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path), Is.EquivalentTo(expected));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 親の表の明細の読み直しは返すページの行だけ(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var page = await _h.IO.GetListAsync(new SearchCondition("Invoice")
            {
                Condition = MultiMatchCondition.And(),
                SortConditions = { new SortCondition { Variable = "Id.Value" } },
                LimitCount = 2,
            }, 0);

            Assert.That(page.Items.Select(Id), Is.EqualTo(new[] { "5001", "5002" }));
            Assert.That(LineNames(page.Items[1]), Is.EqualTo(new[] { "保守サービス (月額)", "作業費" }));
            Assert.That(page.TotalCount, Is.EqualTo(4));
            var expected = listIncludesItems ? Array.Empty<string>() : new[] { "/api/v3/invoice/5001", "/api/v3/invoice/5002" };
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path), Is.EquivalentTo(expected));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 親の表の明細の列を読まない一覧は読み直さない(bool listIncludesItems)
        {
            await StartAsync(listIncludesItems);

            var rows = (await _h.IO.GetListAsync(new SearchCondition("Invoice")
            {
                Condition = MultiMatchCondition.And(),
                SelectFields = { "Id", "InvoiceNumber" },
            }, 0)).Items;

            Assert.That(rows.Select(Id), Is.EquivalentTo(new[] { "5001", "5002", "5003", "5004" }));
            Assert.That(_h.ItemReads("invoice"), Is.Empty);
        }

        [Test]
        public async Task 見積書の明細も読む()
        {
            await StartAsync(true);

            var rows = await ListAsync(module: "EstimateLine");

            Assert.That(rows.Select(e => (Id(e), Num(e, "EstimateId"), Num(e, "Price"))), Is.EquivalentTo(new[] { ("6001:1", (decimal?)6001m, (decimal?)600000m), ("6002:1", 6002m, 80000m) }));
        }

        [Test]
        public async Task 明細の表には書けない()
        {
            await StartAsync(true);

            var add = new ModuleData { Name = "InvoiceLine" };
            add.Fields["Id"] = IdFieldData.NewId();
            add.Fields["Name"] = new TextFieldData { Value = "x" };
            var added = (await _h.IO.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = "InvoiceLine", Id = ((IdFieldData)add.Fields["Id"]).Value!, Add = new() { add } } })).Single();
            var update = new ModuleData { Name = "InvoiceLine" };
            update.Fields["Id"] = new IdFieldData { Value = "5002:1" };
            update.Fields["Name"] = new TextFieldData { Value = "変更" };
            var updated = (await _h.IO.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = "InvoiceLine", Id = "5002:1", Update = new() { update } } })).Single();
            var deleted = (await _h.IO.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = "InvoiceLine", Id = "5002:1", Delete = new() { new ModuleDeleteInfo { ModuleName = "InvoiceLine", Id = "5002:1" } } } })).Single();

            foreach (var result in new[] { added, updated, deleted })
            {
                Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.NotSupported), result.ExceptionMessage);
                Assert.That(result.ExceptionMessage, Does.Contain("is read-only").And.Contain("'items' of 'invoices'"));
            }
            Assert.That(_h.Writes, Is.Empty);
        }

        [Test]
        public async Task 表の定義()
        {
            await StartAsync(true);

            var definition = (await _h.Connector.GetTableDefinitionAsync(MisocaTables.InvoiceItems))!;

            Assert.That(definition.Columns.Select(e => (e.Name, e.NetTypeFullName)).Take(4), Is.EqualTo(new[]
            {
                ("id", typeof(string).FullName), ("invoice_id", typeof(long).FullName), ("line_number", typeof(long).FullName), ("transaction_date", typeof(DateOnly).FullName),
            }));
            Assert.That((await _h.Connector.GetTableDefinitionAsync(MisocaTables.DeliverySlipItems))!.Columns.Select(e => e.Name),
                Is.EqualTo(new[] { "id", "delivery_slip_id", "line_number", "name", "unit_price", "quantity", "price", "unit_name", "tax_type" }));
        }
    }
}
