using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Live
{
    /// <summary>
    /// 実物の Misoca への書き込み。1 回の実行で請求書を 1 件だけ作り、読み直して、ごみ箱へ移す (無料プランの作成の上限は月 10 件)。
    /// 印 (MisocaTest__AllowWrite=1)・検証用の送り先 (MisocaTest__ContactId)・接続文字列の ExpectedUserId が全部あるときだけ動く (LiveFixture.RequireWrite)。
    /// 失敗しても作り直さない (作成の結果が分からないまま送り直すと 2 件になる)。後片付けに失敗したら、Misoca の画面でごみ箱へ移す。
    /// </summary>
    [NonParallelizable]
    public class LiveWriteTest
    {
        static void Check(bool condition, string what) => Assert.That(condition, Is.True, what);

        [Test]
        public async Task 請求書を作って読み直しごみ箱へ移す()
        {
            var contactId = LiveFixture.RequireWrite();
            var io = LiveFixture.IO;
            var subject = "CLB-LIVE-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");

            var data = new ModuleData { Name = "Invoice" };
            data.Fields["Id"] = IdFieldData.NewId();
            data.Fields["IssueDate"] = new DateFieldData { Value = DateOnly.FromDateTime(DateTime.Today) };
            data.Fields["Subject"] = new TextFieldData { Value = subject };
            data.Fields["Contact"] = new LinkFieldData { Value = contactId.ToString() };
            var line = new ModuleData { Name = "InvoiceItem" };
            line.Fields["Name"] = new TextFieldData { Value = "検証品" };
            line.Fields["Quantity"] = new NumberFieldData { Value = 2 };
            line.Fields["UnitPrice"] = new NumberFieldData { Value = 1000 };
            line.Fields["TaxType"] = new TextFieldData { Value = "STANDARD_TAX_10" };
            data.Fields["Items"] = new ListFieldData { Children = { line } };
            var temporaryId = ((IdFieldData)data.Fields["Id"]).Value!;

            var created = (await io.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = "Invoice", Id = temporaryId, Add = new() { data } } })).Single();
            Check(string.IsNullOrEmpty(created.ExceptionMessage), "the invoice was created");
            var id = created.DestinationId;
            try
            {
                var read = (await io.GetListAsync(new SearchCondition("Invoice") { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0)).Items.SingleOrDefault();
                Check(read != null, "the created invoice is read back");
                Check(Field<TextFieldData>(read!, "Subject")?.Value == subject, "the subject is the one sent");
                Check(Field<LinkFieldData>(read!, "Contact")?.Value == contactId.ToString(), "the contact is the one sent");
                var items = Field<ListFieldData>(read!, "Items")!.Children;
                Check(items.Count == 1 && Field<NumberFieldData>(items[0], "Price")?.Value == 2000, "Misoca calculated the price of the line");

                var lines = (await io.GetListAsync(new SearchCondition("InvoiceLine") { Condition = Match("Invoice.Value", MatchComparison.Equal, id) }, 0)).Items;
                Check(lines.Count == 1 && Id(lines[0]) == id + ":1", "the line table has the line");
            }
            finally
            {
                var deleted = (await io.SubmitWithTransactionAsync(new() { new ModuleSubmitData { ModuleName = "Invoice", Id = id, Delete = new() { new ModuleDeleteInfo { ModuleName = "Invoice", Id = id } } } })).Single();
                if (!string.IsNullOrEmpty(deleted.ExceptionMessage)) TestContext.Progress.WriteLine("Could not move the created invoice to the trash. Move it in the Misoca screen.");
                Check(string.IsNullOrEmpty(deleted.ExceptionMessage), "the invoice was moved to the trash");
            }
            //ごみ箱の行は見えない
            var after = (await io.GetListAsync(new SearchCondition("Invoice") { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0)).Items;
            Check(after.Count == 0, "the trashed invoice is not read");
        }
    }
}
