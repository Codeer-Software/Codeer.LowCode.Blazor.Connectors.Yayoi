using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using Misoca.Mock;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>作成 (POST) と、操作の無い表の更新・削除を断ること・書き込みのエラー・PDF。モック + 本物のコネクター + 本体の ModuleDataIO で確かめる (状態の更新・削除は MockStateTest)。</summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockWriteTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        Task<List<ModuleSubmitResult>> SubmitAsync(ModuleSubmitData data) => _h.IO.SubmitWithTransactionAsync(new() { data });

        async Task<ModuleSubmitResult> AddAsync(string module, Action<ModuleData> fill)
        {
            var data = new ModuleData { Name = module };
            data.Fields["Id"] = IdFieldData.NewId();
            fill(data);
            var id = ((IdFieldData)data.Fields["Id"]).Value!;
            return (await SubmitAsync(new ModuleSubmitData { ModuleName = module, Id = id, Add = new() { data } })).Single();
        }

        async Task<ModuleData?> DetailAsync(string module, string id)
            => (await _h.IO.GetListAsync(new SearchCondition(module) { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0)).Items.SingleOrDefault();

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        static JsonObject BodyOf(MockRecordedRequest request) => JsonNode.Parse(request.Body!)!.AsObject();

        static ModuleData Line(string name, decimal? quantity, decimal? unitPrice, string? taxType = "STANDARD_TAX_10")
        {
            var line = new ModuleData { Name = "InvoiceItem" };
            line.Fields["Name"] = new TextFieldData { Value = name };
            line.Fields["Quantity"] = new NumberFieldData { Value = quantity };
            line.Fields["UnitPrice"] = new NumberFieldData { Value = unitPrice };
            line.Fields["TaxType"] = new TextFieldData { Value = taxType };
            //計算の値は送らない (Misoca が計算する)
            line.Fields["Price"] = new NumberFieldData { Value = 1 };
            return line;
        }

        // ---------------------------------------------------------------- 作成

        [Test]
        public async Task 請求書を明細つきで作り採番されたIDがIdになる()
        {
            var result = await AddAsync("Invoice", e =>
            {
                e.Fields["InvoiceNumber"] = new TextFieldData { Value = "INV-0100" };
                e.Fields["IssueDate"] = new DateFieldData { Value = new DateOnly(2026, 7, 31) };
                e.Fields["PaymentDueOn"] = new DateFieldData { Value = new DateOnly(2026, 8, 31) };
                e.Fields["Subject"] = new TextFieldData { Value = "7月分" };
                e.Fields["Contact"] = new LinkFieldData { Value = "3003" };
                e.Fields["Notes"] = new TextFieldData { Value = "備考の\"引用\"" };
                e.Fields["RecipientName"] = new TextFieldData { Value = "読み取り専用の列" };
                e.Fields["Total"] = new NumberFieldData { Value = 1 };
                e.Fields["Items"] = new ListFieldData { Children = { Line("作業費", 2, 8000), Line("お弁当", 3, 980.5m, "REDUCED_TAX_8") } };
            });

            AssertSucceeded(result);
            var created = _h.Mock.Rows("invoices").Last();
            Assert.That(result.DestinationId, Is.EqualTo(created.IdText()));
            Assert.That(created.Text("invoice_number"), Is.EqualTo("INV-0100"));
            Assert.That(created.Text("issue_date"), Is.EqualTo("2026-07-31"));
            Assert.That(created.Text("contact_id"), Is.EqualTo("3003"));
            Assert.That(created.Text("body.notes"), Is.EqualTo("備考の\"引用\""));
            Assert.That(created.Text("recipient_name"), Is.EqualTo("架空システム合同会社"));
            Assert.That(created.Number("body.total_amount"), Is.EqualTo(16000m + 2941.5m));

            //送ったのは書ける列だけ。入れ子は body の中。明細は書ける項目だけ
            var post = _h.Writes.Single();
            Assert.That(post.Path, Is.EqualTo("/api/v3/invoice"));
            var body = BodyOf(post);
            Assert.That(body.Select(e => e.Key), Is.EquivalentTo(new[] { "invoice_number", "issue_date", "payment_due_on", "subject", "contact_id", "body", "items" }));
            Assert.That(body["body"]!.AsObject().Select(e => e.Key), Is.EqualTo(new[] { "notes" }));
            Assert.That(body["contact_id"]!.ToJsonString(), Is.EqualTo("3003"));
            Assert.That(body["issue_date"]!.GetValue<string>(), Is.EqualTo("2026-07-31"));
            var items = body["items"]!.AsArray();
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items.Select(e => e!.AsObject().ContainsKey("price")), Is.All.False);
            Assert.That(items[1]!["tax_type"]!.GetValue<string>(), Is.EqualTo("REDUCED_TAX_8"));

            //読み直すと明細と合計が見える
            var read = (await DetailAsync("Invoice", result.DestinationId))!;
            Assert.That(Field<ListFieldData>(read, "Items")!.Children.Select(e => Field<NumberFieldData>(e, "Price")!.Value), Is.EqualTo(new decimal?[] { 16000m, 2941.5m }));
            Assert.That(Field<NumberFieldData>(read, "Tax")!.Value, Is.EqualTo(created.Number("body.tax")));
        }

        [Test]
        public async Task 取引先と送り先と品目を作る()
        {
            var group = await AddAsync("ContactGroup", e =>
            {
                e.Fields["RecipientName"] = new TextFieldData { Value = "新規テスト株式会社" };
                e.Fields["RecipientTitle"] = new TextFieldData { Value = "御中" };
                e.Fields["InvoiceMailSubject"] = new TextFieldData { Value = "請求書" };
                e.Fields["Trashed"] = new BooleanFieldData { Value = true };
            });
            AssertSucceeded(group);
            var groupRow = _h.Mock.Row("contact_groups", long.Parse(group.DestinationId))!;
            Assert.That(groupRow.Text("recipient_name"), Is.EqualTo("新規テスト株式会社"));
            Assert.That(groupRow.Text("mail_settings.subjects.invoice"), Is.EqualTo("請求書"));
            Assert.That(groupRow.IsTrashed(), Is.False, "読み取り専用の列 (trashed) は送らない");
            Assert.That(BodyOf(_h.Writes.Single()).ContainsKey("trashed"), Is.False);

            var contact = await AddAsync("Contact", e =>
            {
                e.Fields["ContactGroup"] = new LinkFieldData { Value = group.DestinationId };
                e.Fields["RecipientNotes"] = new TextFieldData { Value = "総務部" };
                e.Fields["MailAddress"] = new TextFieldData { Value = "" };
            });
            AssertSucceeded(contact);
            var contactRow = _h.Mock.Row("contacts", long.Parse(contact.DestinationId))!;
            Assert.That(contactRow.Text("contact_group_id"), Is.EqualTo(group.DestinationId));
            Assert.That(contactRow.Text("recipient_name"), Is.EqualTo("新規テスト株式会社"));
            Assert.That(BodyOf(_h.Writes.Last()).ContainsKey("recipient_mail_address"), Is.False, "空の文字は送らない");

            var item = await AddAsync("DealingItem", e =>
            {
                e.Fields["Name"] = new TextFieldData { Value = "新しい品目" };
                e.Fields["UnitPrice"] = new NumberFieldData { Value = 1234.5m };
                e.Fields["ExcludingWithholdingTax"] = new BooleanFieldData { Value = true };
            });
            AssertSucceeded(item);
            var itemRow = _h.Mock.Row("dealing_items", long.Parse(item.DestinationId))!;
            Assert.That(itemRow.Number("unit_price"), Is.EqualTo(1234.5m));
            Assert.That(itemRow.Text("excluding_withholding_tax"), Is.EqualTo("true"));
        }

        [Test]
        public async Task 入力の誤りは理由を伝える()
        {
            var result = await AddAsync("Invoice", e => e.Fields["Subject"] = new TextFieldData { Value = "発行日なし" });

            var ex = FindMisocaException(result.Exception);
            Assert.That(ex?.Kind, Is.EqualTo(MisocaErrorKind.InvalidRequest), result.ExceptionMessage);
            Assert.That(result.ExceptionMessage, Does.Contain("発行日を入力してください").And.Contain("送り先が見つかりません").And.Contain("HTTP 422"));
            Assert.That(_h.Mock.Rows("invoices"), Has.Count.EqualTo(5));
        }

        [Test]
        public async Task 読み取りのトークンで作ると権限の失敗()
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync("AccessToken=" + MockHarness.ReadToken);

            var result = await AddAsync("DealingItem", e => e.Fields["Name"] = new TextFieldData { Value = "x" });
            Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.Forbidden), result.ExceptionMessage);
            Assert.That(result.ExceptionMessage, Does.Contain("write is required"));
            //読むのはできる
            Assert.That((await _h.IO.GetListAsync(new SearchCondition("DealingItem"), 0)).Items, Has.Count.EqualTo(3));
        }

        [Test]
        public async Task 処理されたあとで切れたら結果不明で送り直さない()
        {
            _h.Mock.EnqueueFault(new MockFault { Method = "POST", AbortAfterProcessing = true });

            var result = await AddAsync("DealingItem", e => e.Fields["Name"] = new TextFieldData { Value = "結果不明" });

            Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.WriteResultUnknown), result.ExceptionMessage);
            Assert.That(_h.Writes, Has.Count.EqualTo(1));
            Assert.That(_h.Mock.Rows("dealing_items").Count(e => e.Text("name") == "結果不明"), Is.EqualTo(1), "モックには書かれている");
        }

        [Test]
        public async Task 後の行が失敗したら先に作った行は戻らず報告される()
        {
            var first = new ModuleData { Name = "DealingItem" };
            first.Fields["Id"] = IdFieldData.NewId();
            first.Fields["Name"] = new TextFieldData { Value = "先に作る品目" };
            var second = new ModuleData { Name = "DealingItem" };
            second.Fields["Id"] = IdFieldData.NewId();
            second.Fields["Name"] = new TextFieldData { Value = "" };

            var results = await _h.IO.SubmitWithTransactionAsync(new()
            {
                new ModuleSubmitData { ModuleName = "DealingItem", Id = ((IdFieldData)first.Fields["Id"]).Value!, Add = new() { first } },
                new ModuleSubmitData { ModuleName = "DealingItem", Id = ((IdFieldData)second.Fields["Id"]).Value!, Add = new() { second } },
            });

            //保存は全体で失敗し (結果はどれも同じ失敗)、Misoca に書いた行は戻らないので UnrevertedRecords に載る
            var created = _h.Mock.Rows("dealing_items").Single(e => e.Text("name") == "先に作る品目");
            Assert.That(results, Is.Not.Empty);
            foreach (var result in results)
            {
                Assert.That(result.ExceptionMessage, Does.Contain("品番・品名を入力してください"));
                Assert.That(result.UnrevertedRecords.Select(e => (e.ModuleName, e.Id)), Is.EqualTo(new[] { ("DealingItem", created.IdText()) }));
            }
        }

        // ---------------------------------------------------------------- 操作の無い表の更新・削除は断る

        [Test]
        public async Task 操作の無い表の更新と削除は断り何も送らない()
        {
            var update = new ModuleData { Name = "Estimate" };
            update.Fields["Id"] = new IdFieldData { Value = "6001" };
            update.Fields["EstimateNumber"] = new TextFieldData { Value = "変更" };
            var updated = (await SubmitAsync(new ModuleSubmitData { ModuleName = "Estimate", Id = "6001", Update = new() { update } })).Single();
            var deleted = (await SubmitAsync(new ModuleSubmitData { ModuleName = "DealingItem", Id = "4001", Delete = new() { new ModuleDeleteInfo { ModuleName = "DealingItem", Id = "4001" } } })).Single();

            Assert.That(FindMisocaException(updated.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.NotSupported), updated.ExceptionMessage);
            Assert.That(updated.ExceptionMessage, Does.Contain("cannot be updated").And.Contain("CanUpdate"));
            Assert.That(FindMisocaException(deleted.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.NotSupported), deleted.ExceptionMessage);
            Assert.That(deleted.ExceptionMessage, Does.Contain("cannot be deleted").And.Contain("CanDelete"));
            Assert.That(_h.Writes, Is.Empty);
            Assert.That(_h.Mock.Row("estimates", 6001)!.Text("estimate_number"), Is.EqualTo("EST-0001"));

            foreach (var table in new[] { "estimates", "delivery_slips", "dealing_items", "contacts", "contact_groups" })
            {
                Assert.ThrowsAsync<MisocaException>(() => _h.Connector.UpdateAsync(new ConnectorUpdateCommand
                {
                    TableName = table,
                    Key = { new ConnectorColumnValue { ColumnName = "id", Value = 1L } },
                    Values = { new ConnectorColumnValue { ColumnName = "lock_version", Value = 1L } },
                }), table);
            }
            foreach (var table in new[] { "estimates", "delivery_slips", "dealing_items" })
            {
                Assert.ThrowsAsync<MisocaException>(() => _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = table, Key = { new ConnectorColumnValue { ColumnName = "id", Value = 1L } } }), table);
            }
            Assert.That(_h.Writes, Is.Empty);
        }

        // ---------------------------------------------------------------- PDF

        [Test]
        public async Task 書類のPDF()
        {
            var invoice = await _h.Connection.GetInvoicePdfAsync(5002);
            var estimate = await _h.Connection.GetEstimatePdfAsync(6001);
            var slip = await _h.Connection.GetDeliverySlipPdfAsync(7001);

            Assert.That(Encoding.ASCII.GetString(invoice!), Does.StartWith("%PDF").And.Contain("invoices 5002 INV-0002"));
            Assert.That(Encoding.ASCII.GetString(estimate!), Does.Contain("estimates 6001 EST-0001"));
            Assert.That(Encoding.ASCII.GetString(slip!), Does.Contain("delivery_slips 7001 DS-0001"));
            Assert.That(await _h.Connection.GetInvoicePdfAsync(9999), Is.Null);
            Assert.That(await _h.Connection.GetInvoicePdfAsync(0), Is.Null);
        }
    }
}
