using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using Misoca.Mock;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>
    /// 状態の列の更新 (請求書の請求済・入金済 = 状態の操作の PUT / DELETE) と、削除 (ごみ箱へ移す / 非表示にする操作)。
    /// モック + 本物のコネクター + 本体の ModuleDataIO で確かめる。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockStateTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        async Task<ModuleSubmitResult> UpdateAsync(string id, Action<ModuleData> fill, string module = "Invoice")
        {
            var data = new ModuleData { Name = module };
            data.Fields["Id"] = new IdFieldData { Value = id };
            fill(data);
            return (await _h.IO.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = module, Id = id, Update = new() { data } } })).Single();
        }

        async Task<ModuleSubmitResult> DeleteAsync(string module, string id)
            => (await _h.IO.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = module, Id = id, Delete = new() { new ModuleDeleteInfo { ModuleName = module, Id = id } } } })).Single();

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        static NumberFieldData Number(decimal? value) => new() { Value = value };

        //送った書き込み (メソッドとパス)
        List<string> WriteLines() => _h.Writes.Select(e => e.Method + " " + e.Path).ToList();

        static ConnectorColumnValue Value(string column, object? value) => new() { ColumnName = column, Value = value };

        // ---------------------------------------------------------------- 状態の更新

        [Test]
        public async Task 請求済にする()
        {
            var result = await UpdateAsync("5003", e => e.Fields["InvoiceStatus"] = Number(1));

            AssertSucceeded(result);
            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/invoice/5003/submitted" }));
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("invoice_status"), Is.EqualTo(1m));
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("payment_status"), Is.EqualTo(0m));
        }

        [Test]
        public async Task 入金済に入金日を添える()
        {
            var result = await UpdateAsync("5003", e =>
            {
                e.Fields["PaymentStatus"] = Number(1);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 7, 10) };
            });

            AssertSucceeded(result);
            var put = _h.Writes.Single();
            Assert.That(put.Method + " " + put.Path, Is.EqualTo("PUT /api/v3/invoice/5003/paid"));
            Assert.That(JsonNode.Parse(put.Body!)!.ToJsonString(), Is.EqualTo("{\"paid_on\":\"2026-07-10\"}"));
            var row = _h.Mock.Row("invoices", 5003)!;
            Assert.That(row.Number("payment_status"), Is.EqualTo(1m));
            Assert.That(row.Text("invoice_payment_history.last_paid_on"), Is.EqualTo("2026-07-10"));
        }

        [Test]
        public async Task 入金日が空なら空のJSONを本文にする()
        {
            var result = await UpdateAsync("5002", e => e.Fields["PaymentStatus"] = Number(1));

            AssertSucceeded(result);
            Assert.That(_h.Writes.Single().Body, Is.EqualTo("{}"), "本文は必須 (Swagger)。本文なしでは送らない");
            //モックは Swagger の説明どおり、お支払い期限を入金日にする
            Assert.That(_h.Mock.Row("invoices", 5002)!.Text("invoice_payment_history.last_paid_on"), Is.EqualTo("2026-06-30"));
        }

        [Test]
        public async Task 入金日が今の値と同じでも入金済にするときは送る()
        {
            //未入金のまま入金日の値が残っている行 (Misoca が戻すときに入金日を空にするかは資料から決まらない)
            _h.Mock.SetValue("invoices", 5003, "invoice_payment_history", new JsonObject { ["last_paid_on"] = "2026-07-10" });

            var result = await UpdateAsync("5003", e =>
            {
                e.Fields["PaymentStatus"] = Number(1);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 7, 10) };
            });

            AssertSucceeded(result);
            Assert.That(JsonNode.Parse(_h.Writes.Single().Body!)!.ToJsonString(), Is.EqualTo("{\"paid_on\":\"2026-07-10\"}"));
            Assert.That(_h.Mock.Row("invoices", 5003)!.Text("invoice_payment_history.last_paid_on"), Is.EqualTo("2026-07-10"), "お支払い期限にならない");
        }

        [Test]
        public async Task 入金日を渡さなければ読んだ行の入金日を送る()
        {
            _h.Mock.SetValue("invoices", 5002, "invoice_payment_history", new JsonObject { ["last_paid_on"] = "2026-07-05" });

            var result = await UpdateAsync("5002", e => e.Fields["PaymentStatus"] = Number(1));

            AssertSucceeded(result);
            Assert.That(JsonNode.Parse(_h.Writes.Single().Body!)!.ToJsonString(), Is.EqualTo("{\"paid_on\":\"2026-07-05\"}"));
            Assert.That(_h.Mock.Row("invoices", 5002)!.Text("invoice_payment_history.last_paid_on"), Is.EqualTo("2026-07-05"));
        }

        [Test]
        public async Task 戻すときは入金済から先に戻す()
        {
            var result = await UpdateAsync("5001", e =>
            {
                e.Fields["InvoiceStatus"] = Number(0);
                e.Fields["PaymentStatus"] = Number(0);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = null };
            });

            AssertSucceeded(result);
            Assert.That(WriteLines(), Is.EqualTo(new[] { "DELETE /api/v3/invoice/5001/paid", "DELETE /api/v3/invoice/5001/submitted" }));
            var row = _h.Mock.Row("invoices", 5001)!;
            Assert.That((row.Number("invoice_status"), row.Number("payment_status"), row.Text("invoice_payment_history.last_paid_on")), Is.EqualTo((0m, 0m, (string?)null)));
        }

        [Test]
        public async Task するときは請求済から先にする()
        {
            var result = await UpdateAsync("5003", e =>
            {
                e.Fields["PaymentStatus"] = Number(1);
                e.Fields["InvoiceStatus"] = Number(1);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 7, 1) };
            });

            AssertSucceeded(result);
            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/invoice/5003/submitted", "PUT /api/v3/invoice/5003/paid" }));
        }

        [Test]
        public async Task 二つ目が失敗したら一つ目は残りどこまで書いたかを伝える()
        {
            //5004 はお支払い期限が無いので、入金日を省いた入金済はモックで 422 になる
            var result = await UpdateAsync("5004", e =>
            {
                e.Fields["InvoiceStatus"] = Number(1);
                e.Fields["PaymentStatus"] = Number(1);
            });

            var ex = FindMisocaException(result.Exception);
            Assert.That(ex?.Kind, Is.EqualTo(MisocaErrorKind.InvalidRequest), result.ExceptionMessage);
            Assert.That(ex!.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.UnprocessableEntity));
            Assert.That(result.ExceptionMessage, Does.Contain("stopped at 'PUT paid'").And.Contain("'PUT submitted' was written").And.Contain("入金日を入力してください"));
            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/invoice/5004/submitted", "PUT /api/v3/invoice/5004/paid" }), "送り直さない");
            Assert.That(_h.Mock.Row("invoices", 5004)!.Number("invoice_status"), Is.EqualTo(1m), "1 つ目は書かれたまま");
        }

        [Test]
        public async Task 一つ目が失敗したら元の例外のまま()
        {
            _h.Mock.EnqueueFault(new MockFault { Method = "PUT", Status = 500 });

            var result = await UpdateAsync("5003", e => e.Fields["InvoiceStatus"] = Number(1));

            Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.WriteResultUnknown), result.ExceptionMessage);
            Assert.That(_h.Writes, Has.Count.EqualTo(1), "送り直さない");
        }

        [Test]
        public async Task 今と同じ値の列は送らない()
        {
            //読み取り専用の列も、今と同じ値なら黙って飛ばす
            var result = await UpdateAsync("5002", e =>
            {
                e.Fields["InvoiceStatus"] = Number(1);
                e.Fields["PaymentStatus"] = Number(0);
                e.Fields["Subject"] = new TextFieldData { Value = "5月分 保守サービス・作業費" };
                e.Fields["IssueDate"] = new DateFieldData { Value = new DateOnly(2026, 5, 31) };
            });

            AssertSucceeded(result);
            Assert.That(_h.Writes, Is.Empty);
        }

        [Test]
        public async Task 状態でない列を変えると列名を伝えて何も送らない()
        {
            var result = await UpdateAsync("5003", e =>
            {
                e.Fields["InvoiceStatus"] = Number(1);
                e.Fields["Subject"] = new TextFieldData { Value = "変更" };
                e.Fields["Notes"] = new TextFieldData { Value = "変更" };
            });

            Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.InvalidRequest), result.ExceptionMessage);
            Assert.That(result.ExceptionMessage, Does.Contain("'subject', 'body_notes'").And.Contain("invoice_status").And.Contain("Nothing was sent"));
            Assert.That(_h.Writes, Is.Empty);
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("invoice_status"), Is.EqualTo(0m));
        }

        [TestCase(2)]
        [TestCase(-1)]
        public async Task 状態の列は0か1だけ(decimal value)
        {
            var result = await UpdateAsync("5003", e => e.Fields["PaymentStatus"] = Number(value));

            Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.InvalidRequest), result.ExceptionMessage);
            Assert.That(result.ExceptionMessage, Does.Contain("takes 0 or 1"));
            Assert.That(_h.Writes, Is.Empty);
        }

        [Test]
        public void 状態の列に小数や文字は書けない()
        {
            foreach (var value in new object[] { 0.5m, "x" })
            {
                var ex = Assert.ThrowsAsync<MisocaException>(() => _h.Connector.UpdateAsync(new ConnectorUpdateCommand
                {
                    TableName = "invoices",
                    Key = { Value("id", 5003L) },
                    Values = { Value("payment_status", value) },
                }))!;
                Assert.That(ex.Message, Does.Contain("takes 0 or 1"), value.ToString());
            }
            Assert.That(_h.Writes, Is.Empty);
        }

        [Test]
        public async Task 入金日は入金済にするときだけ書ける()
        {
            //入金済のまま入金日だけ変える
            var onlyDate = await UpdateAsync("5001", e => e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 5, 25) });
            //未入金に戻すのに入金日を入れる
            var clearWithDate = await UpdateAsync("5001", e =>
            {
                e.Fields["PaymentStatus"] = Number(0);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 5, 25) };
            });

            foreach (var result in new[] { onlyDate, clearWithDate })
            {
                Assert.That(FindMisocaException(result.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.InvalidRequest), result.ExceptionMessage);
                Assert.That(result.ExceptionMessage, Does.Contain("invoice_payment_history_last_paid_on").And.Contain("only together with setting 'payment_status' to 1"));
            }
            Assert.That(_h.Writes, Is.Empty);

            //未入金に戻すとき、入金日は今と同じ値でもよい
            var clearWithSame = await UpdateAsync("5001", e =>
            {
                e.Fields["PaymentStatus"] = Number(0);
                e.Fields["LastPaidOn"] = new DateFieldData { Value = new DateOnly(2026, 5, 20) };
            });
            AssertSucceeded(clearWithSame);
            Assert.That(WriteLines(), Is.EqualTo(new[] { "DELETE /api/v3/invoice/5001/paid" }));
        }

        [Test]
        public async Task 楽観ロックの版を読んで確かめる()
        {
            var key = new List<ConnectorColumnValue> { Value("id", 5003L) };
            var first = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand
            {
                TableName = "invoices",
                Key = key,
                Values = { Value("invoice_status", 1L), Value("lock_version", 1L) },
                ExpectedVersion = Value("lock_version", 0L),
            });
            Assert.That(first.IsUpdated, Is.True);
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("lock_version"), Is.EqualTo(1m), "版は Misoca が進める");

            //古い版では書かない (読んだだけで送らない)
            _h.Mock.ClearRequests();
            var stale = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand
            {
                TableName = "invoices",
                Key = key,
                Values = { Value("payment_status", 1L) },
                ExpectedVersion = Value("lock_version", 0L),
            });
            Assert.That(stale.IsUpdated, Is.False);
            Assert.That(_h.Writes, Is.Empty);
            Assert.That(_h.ItemReads("invoice"), Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 楽観ロックのフィールドで古い版は衝突になる()
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editDesign: d =>
                d.Modules.Find("Invoice")!.Fields.Add(new OptimisticLockingFieldDesign { Name = "Lock", DbColumn = "lock_version" }));

            var read = (await _h.IO.GetListAsync(new SearchCondition("Invoice") { Condition = Match("Id.Value", MatchComparison.Equal, "5003") }, 0)).Items.Single();
            //読んだあとで別の更新が入る
            _h.Mock.SetValue("invoices", 5003, "lock_version", 7);

            var result = await UpdateAsync("5003", e =>
            {
                e.Fields["InvoiceStatus"] = Number(1);
                e.Fields["Lock"] = read.Fields["Lock"];
            });

            Assert.That(result.ExceptionMessage, Is.Not.Empty);
            Assert.That(_h.Writes, Is.Empty);
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("invoice_status"), Is.EqualTo(0m));
        }

        [Test]
        public async Task 条件に合わない行と無い行とごみ箱の行は書かない()
        {
            //条件 (削除済みでないこと) は読んだ行にメモリで当てる。5001 は処理済 (archived_at に値)
            var notMatched = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand
            {
                TableName = "invoices",
                Key = { Value("id", 5001L) },
                Values = { Value("invoice_status", 0L) },
                Where = new ConnectorIsNullCondition { Column = new ConnectorColumnRef { Name = "archived_at" } },
            });
            var matched = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand
            {
                TableName = "invoices",
                Key = { Value("id", 5003L) },
                Values = { Value("invoice_status", 1L) },
                Where = new ConnectorIsNullCondition { Column = new ConnectorColumnRef { Name = "archived_at" } },
            });
            var missing = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand { TableName = "invoices", Key = { Value("id", 9999L) }, Values = { Value("invoice_status", 1L) } });
            var trashed = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand { TableName = "invoices", Key = { Value("id", 5005L) }, Values = { Value("invoice_status", 1L) } });
            var notId = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand { TableName = "invoices", Key = { Value("id", "abc") }, Values = { Value("invoice_status", 1L) } });

            Assert.That((notMatched.IsUpdated, matched.IsUpdated, missing.IsUpdated, trashed.IsUpdated, notId.IsUpdated), Is.EqualTo((false, true, false, false, false)));
            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/invoice/5003/submitted" }));
        }

        [Test]
        public async Task 確かめた後に行が無くなったら書かなかったことにする()
        {
            _h.Mock.EnqueueFault(new MockFault { Method = "PUT", Status = 404 });

            var result = await _h.Connector.UpdateAsync(new ConnectorUpdateCommand { TableName = "invoices", Key = { Value("id", 5003L) }, Values = { Value("invoice_status", 1L) } });

            Assert.That(result.IsUpdated, Is.False);
        }

        [Test]
        public async Task 表に無い列はエラー()
        {
            var ex = Assert.ThrowsAsync<MisocaException>(() => _h.Connector.UpdateAsync(new ConnectorUpdateCommand
            {
                TableName = "invoices",
                Key = { Value("id", 5003L) },
                Values = { Value("no_such_column", 1L) },
            }))!;
            Assert.That(ex.Message, Does.Contain("no column 'no_such_column'"));
            Assert.That(_h.ApiRequests, Is.Empty, "読む前に断る");
        }

        // ---------------------------------------------------------------- 削除 (ごみ箱へ移す・非表示にする)

        [TestCase(true)]
        [TestCase(false)]
        public async Task 請求書の削除はごみ箱へ移す(bool getByIdReturnsHidden)
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: m => m.Behavior.GetByIdReturnsHidden = getByIdReturnsHidden);

            var result = await DeleteAsync("Invoice", "5002");

            AssertSucceeded(result);
            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/invoice/5002/trashed" }));
            Assert.That(_h.Mock.Row("invoices", 5002)!.IsInTrash(), Is.True);
            var list = await _h.IO.GetListAsync(new SearchCondition("Invoice"), 0);
            Assert.That(list.Items.Select(Id), Is.EquivalentTo(new[] { "5001", "5003", "5004" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 既にごみ箱にある行と無い行は何もしない(bool getByIdReturnsHidden)
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync(editMock: m => m.Behavior.GetByIdReturnsHidden = getByIdReturnsHidden);

            await _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = "invoices", Key = { Value("id", 5005L) } });
            await _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = "invoices", Key = { Value("id", 9999L) } });
            await _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = "contacts", Key = { Value("id", 3004L) } });
            await _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = "contacts", Key = { Value("id", "x") } });

            Assert.That(_h.Writes, Is.Empty);
        }

        [Test]
        public async Task 取引先と送り先の削除は非表示にする()
        {
            AssertSucceeded(await DeleteAsync("Contact", "3002"));
            AssertSucceeded(await DeleteAsync("ContactGroup", "2002"));

            Assert.That(WriteLines(), Is.EqualTo(new[] { "PUT /api/v3/contact/3002/trashed", "PUT /api/v3/contact_group/2002/trashed" }));
            Assert.That(_h.Mock.Row("contacts", 3002)!.IsTrashed(), Is.True);
            Assert.That(_h.Mock.Row("contact_groups", 2002)!.IsTrashed(), Is.True);
            Assert.That((await _h.IO.GetListAsync(new SearchCondition("Contact"), 0)).Items.Select(Id), Does.Not.Contain("3002"));
        }

        [Test]
        public async Task ごみ箱へ移した後に行が無くなっていても何もしない()
        {
            _h.Mock.EnqueueFault(new MockFault { Method = "PUT", Status = 404 });

            await _h.Connector.DeleteAsync(new ConnectorDeleteCommand { TableName = "invoices", Key = { Value("id", 5003L) } });

            Assert.That(_h.Writes, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 読み取りのトークンでは権限の失敗()
        {
            await _h.DisposeAsync();
            _h = await MockHarness.StartAsync("AccessToken=" + MockHarness.ReadToken);

            var updated = await UpdateAsync("5003", e => e.Fields["InvoiceStatus"] = Number(1));
            var deleted = await DeleteAsync("Invoice", "5003");

            Assert.That(FindMisocaException(updated.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.Forbidden), updated.ExceptionMessage);
            Assert.That(FindMisocaException(deleted.Exception)?.Kind, Is.EqualTo(MisocaErrorKind.Forbidden), deleted.ExceptionMessage);
            Assert.That(_h.Mock.Row("invoices", 5003)!.Number("invoice_status"), Is.EqualTo(0m));
            Assert.That(_h.Mock.Row("invoices", 5003)!.IsInTrash(), Is.False);
        }
    }
}
