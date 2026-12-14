using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>
    /// モック + 本物のコネクター + 本体の ModuleDataIO で、定義・一覧・条件・並び・ページ・件数・結合・exists を確かめる。
    /// 期待値はモックの中身 (Rows) から計算する (応答をそのまま信じない)。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockReadTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        async Task<List<string>> IdsAsync(string module, MatchConditionBase? condition, params SortCondition[] sorts)
        {
            var search = new SearchCondition(module) { Condition = condition };
            search.SortConditions.AddRange(sorts);
            return (await _h.IO.GetListAsync(search, 0)).Items.Select(Id).ToList();
        }

        //一覧に出る請求書 (ごみ箱を除く・処理済を含む)
        List<JsonObject> Invoices => _h.Mock.Rows("invoices").Where(e => !e.IsInTrash()).ToList();
        List<JsonObject> Contacts => _h.Mock.Rows("contacts").Where(e => !e.IsTrashed()).ToList();
        List<JsonObject> Groups => _h.Mock.Rows("contact_groups").Where(e => !e.IsTrashed()).ToList();

        //既定の並び (Id の降順)
        static List<string> Desc(IEnumerable<JsonObject> rows) => rows.Select(e => e.LongId()).OrderByDescending(e => e).Select(e => e.ToString(CultureInfo.InvariantCulture)).ToList();

        // ---------------------------------------------------------------- 定義

        [Test]
        public async Task 定義は固定で全部の列がnullableで日時はUTC()
        {
            var tables = await _h.Connector.GetTableDefinitionsAsync();

            Assert.That(tables.Select(e => e.Name), Is.EqualTo(MisocaTables.All));
            Assert.That(tables.SelectMany(e => e.Columns).Select(e => e.IsNullable), Is.All.True);
            var invoice = tables.Single(e => e.Name == MisocaTables.Invoices).Columns.ToDictionary(e => e.Name);
            Assert.That(invoice["id"].NetTypeFullName, Is.EqualTo(typeof(long).FullName));
            Assert.That(invoice["contact_id"].NetTypeFullName, Is.EqualTo(typeof(long).FullName));
            Assert.That(invoice["issue_date"].NetTypeFullName, Is.EqualTo(typeof(DateOnly).FullName));
            Assert.That(invoice["body_total_amount_including_tax"].NetTypeFullName, Is.EqualTo(typeof(decimal).FullName));
            Assert.That(invoice["items"].NetTypeFullName, Is.EqualTo(typeof(string).FullName));
            Assert.That(invoice["created_at"].NetTypeFullName, Is.EqualTo(typeof(DateTime).FullName));
            Assert.That(invoice["created_at"].IsUtcInstant, Is.True);
            Assert.That(invoice["issue_date"].IsUtcInstant, Is.False);

            Assert.That((await _h.Connector.GetTableDefinitionAsync("invoices"))!.Name, Is.EqualTo("invoices"));
            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.Connector.GetTableDefinitionAsync("Invoices"))!;
            Assert.That(ex.Message, Does.Contain("contact_groups, contacts"));
            //定義を返すだけで Misoca には問い合わせない
            Assert.That(_h.Mock.Requests, Is.Empty);
        }

        // ---------------------------------------------------------------- 全件・値

        [Test]
        public async Task 全件はごみ箱を除き処理済を含み値は列の型()
        {
            var result = await _h.IO.GetListAsync(new SearchCondition("Invoice"), 0);

            Assert.That(result.Items.Select(Id), Is.EqualTo(Desc(Invoices)));
            Assert.That(result.Items.Select(Id), Does.Contain("5001").And.Not.Contain("5005"));
            Assert.That(_h.ListReads("invoices").Single().Query("type"), Is.EqualTo("untrashed"));
            Assert.That(_h.ListReads("invoices").Single().Query("per_page"), Is.EqualTo("100"));

            var row = result.Items.Single(e => Id(e) == "5002");
            var raw = _h.Mock.Row("invoices", 5002)!;
            Assert.That(Field<TextFieldData>(row, "InvoiceNumber")!.Value, Is.EqualTo("INV-0002"));
            Assert.That(Field<DateFieldData>(row, "IssueDate")!.Value, Is.EqualTo(new DateOnly(2026, 5, 31)));
            Assert.That(Field<NumberFieldData>(row, "Total")!.Value, Is.EqualTo(raw.Number("body.total_amount_including_tax")));
            Assert.That(Field<NumberFieldData>(row, "Subtotal")!.Value, Is.EqualTo(78000m));
            Assert.That(Field<TextFieldData>(row, "Notes")!.Value, Is.EqualTo("お振込手数料はご負担ください。"));
            Assert.That(Field<TextFieldData>(row, "SenderName")!.Value, Is.EqualTo("CLBテスト商事株式会社"));
            Assert.That(Field<DateTimeFieldData>(row, "CreatedAt")!.Value, Is.EqualTo(new DateTime(2026, 5, 31, 9, 0, 0)));
            Assert.That(Field<BooleanFieldData>(row, "Issued")!.Value, Is.True);
            Assert.That(Field<LinkFieldData>(row, "Contact")!.Value, Is.EqualTo("3001"));
            var paid = result.Items.Single(e => Id(e) == "5001");
            Assert.That(Field<DateFieldData>(paid, "LastPaidOn")!.Value, Is.EqualTo(new DateOnly(2026, 5, 20)));
        }

        [Test]
        public async Task 明細はJSONの列で行モジュールに読める()
        {
            var invoice = (await _h.IO.GetListAsync(new SearchCondition("Invoice") { Condition = Match("Id.Value", MatchComparison.Equal, "5002") }, 0)).Items.Single();

            var lines = Field<ListFieldData>(invoice, "Items")!.Children;
            Assert.That(lines.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "保守サービス (月額)", "作業費" }));
            Assert.That(lines.Select(e => Field<NumberFieldData>(e, "Quantity")!.Value), Is.EqualTo(new decimal?[] { 1m, 3.5m }));
            Assert.That(lines.Select(e => Field<NumberFieldData>(e, "Price")!.Value), Is.EqualTo(new decimal?[] { 50000m, 28000m }));
            //1 件の読み出しは ID の API (一覧は読まない)
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path), Is.EqualTo(new[] { "/api/v3/invoice/5002" }));
            Assert.That(_h.ListReads("invoices"), Is.Empty);
        }

        // ---------------------------------------------------------------- ID の読み方

        [Test]
        public async Task IDの一致は1件ずつ読みほかの条件もメモリで当てる()
        {
            Assert.That(await IdsAsync("Invoice", Match("Id.Value", MatchComparison.Equal, "5003")), Is.EqualTo(new[] { "5003" }));
            Assert.That(await IdsAsync("Invoice", MultiMatchCondition.And(Match("Id.Value", MatchComparison.Equal, "5003"), Match("Subject.Value", MatchComparison.Equal, "違う件名"))), Is.Empty);
            Assert.That(await IdsAsync("Invoice", Match("Id.Value", MatchComparison.In, new List<string> { "5002", "5004", "9999", "5005" })), Is.EqualTo(new[] { "5004", "5002" }));
            //ごみ箱の行は ID で読んでも返さない
            Assert.That(await IdsAsync("Invoice", Match("Id.Value", MatchComparison.Equal, "5005")), Is.Empty);
            Assert.That(_h.ListReads("invoices"), Is.Empty);
            Assert.That(_h.ItemReads("invoice").Select(e => e.Path.Split('/').Last()), Is.EqualTo(new[] { "5003", "5003", "5002", "5004", "9999", "5005", "5005" }));
        }

        [Test]
        public async Task IDの否定や範囲は一覧を読む()
        {
            Assert.That(await IdsAsync("Invoice", Not(Match("Id.Value", MatchComparison.Equal, "5003"))), Is.EqualTo(Desc(Invoices.Where(e => e.LongId() != 5003))));
            Assert.That(await IdsAsync("Invoice", Match("Id.Value", MatchComparison.GreaterThanOrEqual, "5003")), Is.EqualTo(Desc(Invoices.Where(e => e.LongId() >= 5003))));
            Assert.That(_h.ItemReads("invoice"), Is.Empty);
            Assert.That(_h.ListReads("invoices"), Has.Count.EqualTo(2));
        }

        // ---------------------------------------------------------------- 条件

        [Test]
        public async Task 比較と否定()
        {
            var due = new DateOnly(2026, 6, 30);
            Assert.That(await IdsAsync("Invoice", Match("PaymentDueOn.Value", MatchComparison.Equal, due)),
                Is.EqualTo(Desc(Invoices.Where(e => e.Text("payment_due_on") == "2026-06-30"))));
            Assert.That(await IdsAsync("Invoice", Match("Total.Value", MatchComparison.GreaterThan, 50000m)),
                Is.EqualTo(Desc(Invoices.Where(e => e.Number("body.total_amount_including_tax") > 50000m))));
            Assert.That(await IdsAsync("Invoice", Not(Match("Total.Value", MatchComparison.GreaterThan, 50000m))),
                Is.EqualTo(Desc(Invoices.Where(e => e.Number("body.total_amount_including_tax") <= 50000m))));
            Assert.That(await IdsAsync("Invoice", Match("IssueDate.Value", MatchComparison.LessThan, new DateOnly(2026, 6, 1))),
                Is.EqualTo(new[] { "5003", "5002", "5001" }));
            Assert.That(await IdsAsync("Invoice", Match("Issued.Value", MatchComparison.Equal, true)), Is.EqualTo(new[] { "5002", "5001" }));
            Assert.That(await IdsAsync("Invoice", Match("CreatedAt.Value", MatchComparison.GreaterThanOrEqual, new DateTime(2026, 6, 1, 0, 0, 0))),
                Is.EqualTo(new[] { "5004", "5003" }));
        }

        [Test]
        public async Task 空の条件と否定は空でない行()
        {
            var isNull = await IdsAsync("Invoice", Match("Subject.Value", MatchComparison.Equal, null));
            var notNull = await IdsAsync("Invoice", Not(Match("Subject.Value", MatchComparison.Equal, null)));
            Assert.That(isNull, Is.EqualTo(Desc(Invoices.Where(e => e.Text("subject") == null))));
            Assert.That(isNull, Is.EqualTo(new[] { "5004" }));
            Assert.That(notNull, Is.EqualTo(Desc(Invoices.Where(e => e.Text("subject") != null))));

            //比較は空の行に当たらない (否定でも)
            var notEqual = await IdsAsync("Invoice", Match("Subject.Value", MatchComparison.NotEqual, "会議用お弁当"));
            Assert.That(notEqual, Is.EqualTo(new[] { "5002", "5001" }));
            Assert.That(await IdsAsync("Invoice", Not(Match("Subject.Value", MatchComparison.Equal, "会議用お弁当"))), Is.EqualTo(new[] { "5002", "5001" }));
        }

        [Test]
        public async Task inとnot_inと部分一致()
        {
            var values = new List<string> { "INV-0001", "INV-0003", "INV-9999" };
            Assert.That(await IdsAsync("Invoice", Match("InvoiceNumber.Value", MatchComparison.In, values)), Is.EqualTo(new[] { "5003", "5001" }));
            Assert.That(await IdsAsync("Invoice", Match("InvoiceNumber.Value", MatchComparison.NotIn, values)), Is.EqualTo(new[] { "5004", "5002" }));
            Assert.That(await IdsAsync("Invoice", Match("Subject.Value", MatchComparison.Like, "保守")), Is.EqualTo(new[] { "5002", "5001" }));
            Assert.That(await IdsAsync("Invoice", Not(Match("Subject.Value", MatchComparison.Like, "保守"))), Is.EqualTo(new[] { "5003" }));
            //部分一致の記号は文字として扱う
            Assert.That(await IdsAsync("Invoice", Match("Subject.Value", MatchComparison.Like, "%")), Is.Empty);
            Assert.That(await IdsAsync("Contact", Match("RecipientNotes.Value", MatchComparison.Like, "テスト")), Is.EqualTo(new[] { "3002", "3001" }));
        }

        // ---------------------------------------------------------------- 並び・ページ・件数

        [Test]
        public async Task 並びは空を後ろにしてキーで決める()
        {
            var asc = await IdsAsync("Invoice", null, new SortCondition { Variable = "PaymentDueOn.Value" });
            var desc = await IdsAsync("Invoice", null, new SortCondition { Variable = "PaymentDueOn.Value", IsDescending = true });
            var two = await IdsAsync("Invoice", null, new SortCondition { Variable = "IssueDate.Value", IsDescending = true }, new SortCondition { Variable = "Total.Value" });

            Assert.That(asc, Is.EqualTo(new[] { "5001", "5002", "5003", "5004" }));
            //降順では空が前 (昇順の逆)。同じ値はキーの昇順
            Assert.That(desc, Is.EqualTo(new[] { "5004", "5002", "5003", "5001" }));
            Assert.That(two, Is.EqualTo(new[] { "5004", "5003", "5002", "5001" }));
            Assert.That(await IdsAsync("Contact", null, new SortCondition { Variable = "RecipientCode.Value", IsDescending = true }), Is.EqualTo(new[] { "3003", "3002", "3001" }));
        }

        [Test]
        public async Task ページと件数はメモリで切る()
        {
            var condition = new SearchCondition("Invoice") { LimitCount = 3 };
            condition.SortConditions.Add(new SortCondition { Variable = "Id.Value" });
            var first = await _h.IO.GetListAsync(condition, 0);
            var second = await _h.IO.GetListAsync(condition, 1);

            Assert.That(first.Items.Select(Id), Is.EqualTo(new[] { "5001", "5002", "5003" }));
            Assert.That(second.Items.Select(Id), Is.EqualTo(new[] { "5004" }));
            Assert.That(first.TotalCount, Is.EqualTo(4));
            Assert.That(second.TotalCount, Is.EqualTo(4));
        }

        [Test]
        public async Task 二ページ以上をたどる()
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: e => e.Behavior.MaxPerPage = 2);
            for (var i = 0; i < 5; i++) _h.Mock.AddRow("dealing_items", new JsonObject { ["name"] = $"追加品目{i}", ["unit_price"] = 100 + i });

            var ids = await IdsAsync("DealingItem", null);

            Assert.That(ids, Is.EqualTo(Desc(_h.Mock.Rows("dealing_items"))));
            Assert.That(ids, Has.Count.EqualTo(8));
            var reads = _h.ListReads("dealing_items");
            Assert.That(reads, Has.Count.EqualTo(4));
            Assert.That(reads.Select(e => e.Query("page")), Is.EqualTo(new string?[] { null, "2", "3", "4" }));
            Assert.That(reads.Select(e => e.Query("per_page")), Is.All.EqualTo("100"));
        }

        //Link の next の URL が要求のクエリ (type=untrashed・per_page) を引き継いでも引き継がなくても、最初のクエリ + page で読むので同じ行になる
        [TestCase(true)]
        [TestCase(false)]
        public async Task 書類の次ページはLinkのクエリによらず最初のクエリで読む(bool keepQuery)
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: e =>
            {
                e.Behavior.MaxPerPage = 2;
                e.Behavior.NextLinkKeepsQuery = keepQuery;
            });
            for (var i = 0; i < 3; i++) _h.Mock.AddRow("invoices", new JsonObject { ["invoice_number"] = $"INV-1{i:000}", ["archived_at"] = "2026-06-20T09:00:00.000+09:00" });

            var ids = await IdsAsync("Invoice", null);

            var expected = Desc(_h.Mock.Rows("invoices").Where(e => e["trashed_at"] == null));
            Assert.That(ids, Is.EqualTo(expected), "処理済の行も落とさず、ごみ箱の行は入れない");
            Assert.That(ids, Has.Count.EqualTo(7).And.Contain("5001").And.Not.Contain("5005"));
            var reads = _h.ListReads("invoices");
            Assert.That(reads.Select(e => e.Query("page")), Is.EqualTo(new string?[] { null, "2", "3", "4" }));
            Assert.That(reads.Select(e => e.Query("type")), Is.All.EqualTo("untrashed"));
            Assert.That(reads.Select(e => e.Query("per_page")), Is.All.EqualTo("100"));
        }

        [Test]
        public async Task 上限を超えたら例外()
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync("AccessToken=" + MockHarness.WriteToken + ";MaxRows=3");

            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.IO.GetListAsync(new SearchCondition("Invoice") { LimitCount = 1 }, 0))!;
            Assert.That(ex.Message, Does.Contain("MaxRows"));
            Assert.That(await IdsAsync("Contact", null), Has.Count.EqualTo(3));
        }

        // ---------------------------------------------------------------- 結合・exists

        [Test]
        public async Task リンク越しの項目は結合で読み条件にも使える()
        {
            var invoices = (await _h.IO.GetListAsync(new SearchCondition("Invoice"), 0)).Items;
            var contacts = _h.Mock.Rows("contacts").ToDictionary(e => e.IdText());
            foreach (var invoice in invoices)
            {
                var contactId = Field<LinkFieldData>(invoice, "Contact")!.Value!;
                Assert.That(Field<TextFieldData>(invoice, "Contact.RecipientCode")?.Value, Is.EqualTo(contacts[contactId].Text("recipient_code")));
                Assert.That(Field<LinkFieldData>(invoice, "Contact")!.DisplayText, Is.EqualTo(contacts[contactId].Text("recipient_name")));
            }

            var ids = await IdsAsync("Invoice", Match("Contact.RecipientNotes.Value", MatchComparison.Like, "経理部"));
            Assert.That(ids, Is.EqualTo(Desc(Invoices.Where(e => e.Text("contact_id") == "3001"))));
            var empty = await IdsAsync("Invoice", Match("Contact.RecipientNotes.Value", MatchComparison.Equal, null));
            Assert.That(empty, Is.EqualTo(Desc(Invoices.Where(e => e.Text("contact_id") == "3003"))));
        }

        [Test]
        public async Task 非表示の取引先への結合は空になる()
        {
            //送り先 3004 は非表示の取引先 2003 の送り先 (送り先も非表示)。表示中の送り先を非表示の取引先に結んでも、結合先は空
            _h.Mock.SetValue("contacts", 3003, "contact_group_id", 2003);

            var contact = (await _h.IO.GetListAsync(new SearchCondition("Contact") { Condition = Match("Id.Value", MatchComparison.Equal, "3003") }, 0)).Items.Single();
            Assert.That(Field<LinkFieldData>(contact, "ContactGroup")!.Value, Is.EqualTo("2003"));
            Assert.That(Field<TextFieldData>(contact, "ContactGroup.RecipientRuby")?.Value, Is.Null);
        }

        [Test]
        public async Task 一覧の項目での条件はexistsで送り先のある取引先を探す()
        {
            var ids = await IdsAsync("ContactGroup", Match("Contacts.RecipientNotes.Value", MatchComparison.Like, "購買部"));
            var none = await IdsAsync("ContactGroup", Not(Match("Contacts.RecipientNotes.Value", MatchComparison.Like, "購買部")));

            Assert.That(ids, Is.EqualTo(new[] { "2001" }));
            Assert.That(none, Is.EqualTo(new[] { "2002" }));

            var group = (await _h.IO.GetListAsync(new SearchCondition("ContactGroup") { Condition = Match("Id.Value", MatchComparison.Equal, "2001") }, 0)).Items.Single();
            Assert.That(Field<TextFieldData>(group, "InvoiceMailSubject")!.Value, Is.EqualTo("請求書のご送付"));
        }

        [Test]
        public async Task 取引先の送り先の一覧()
        {
            var contacts = await IdsAsync("Contact", MultiMatchCondition.And(Match("ContactGroup.Value", MatchComparison.Equal, "2001")));
            Assert.That(contacts, Is.EqualTo(Desc(Contacts.Where(e => e.Text("contact_group_id") == "2001"))));
            Assert.That(contacts, Is.EqualTo(new[] { "3002", "3001" }));
        }

        // ---------------------------------------------------------------- 資料から決まらない挙動 (両側)

        [TestCase(true)]
        [TestCase(false)]
        public async Task 取引先と送り先の一覧はページに分かれても分かれなくても同じ(bool paginate)
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: e =>
            {
                e.Behavior.PaginateContacts = paginate;
                e.Behavior.DefaultPerPage = 2;
            });
            for (var i = 0; i < 3; i++) _h.Mock.AddRow("contacts", new JsonObject { ["contact_group_id"] = 2002, ["recipient_name"] = $"追加の送り先{i}" });

            var ids = await IdsAsync("Contact", null);

            Assert.That(ids, Is.EqualTo(Desc(_h.Mock.Rows("contacts").Where(e => !e.IsTrashed()))));
            Assert.That(ids, Has.Count.EqualTo(6));
            var reads = _h.ListReads("contacts");
            Assert.That(reads, Has.Count.EqualTo(paginate ? 3 : 1));
            Assert.That(reads[0].QueryString, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task IDで読んだごみ箱の行は返っても返らなくても出さない(bool returnsHidden)
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: e => e.Behavior.GetByIdReturnsHidden = returnsHidden);

            Assert.That(await IdsAsync("Invoice", Match("Id.Value", MatchComparison.Equal, "5005")), Is.Empty);
            Assert.That(await IdsAsync("Contact", Match("Id.Value", MatchComparison.Equal, "3004")), Is.Empty);
            Assert.That(await IdsAsync("ContactGroup", Match("Id.Value", MatchComparison.In, new List<string> { "2001", "2003" })), Is.EqualTo(new[] { "2001" }));
        }
    }
}
