using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text;
using System.Text.Json;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Live
{
    /// <summary>
    /// 実物の Misoca の読み出し (各表の一覧・ID で 1 件・2 ページ目・明細の表・PDF・/user/me)。
    /// 実物の値は出さない: 比べるのはプログラムの中だけで、失敗の文言にも値を入れない (Is.True で合否だけ)。
    /// </summary>
    [NonParallelizable]
    public class LiveReadTest
    {
        static IEnumerable<string> Tables => MisocaTables.All;

        static void Check(bool condition, string what) => Assert.That(condition, Is.True, what);

        static async Task<List<ModuleData>> ListAsync(string module, MatchConditionBase? condition = null, int? limit = null, int page = 0)
            => (await LiveFixture.IO.GetListAsync(new SearchCondition(module) { Condition = condition ?? MultiMatchCondition.And(), LimitCount = limit }, page)).Items;

        [TestCaseSource(nameof(Tables))]
        public async Task 各表の一覧を全部の列で読める(string table)
        {
            var definition = (await LiveFixture.Connector.GetTableDefinitionAsync(table))!;
            var result = await LiveFixture.Connector.SelectAsync(new ConnectorSelectQuery
            {
                Source = new ConnectorRowSource { TableName = table },
                Columns = definition.Columns.Select(e => new ConnectorColumnRef { Name = e.Name }).ToList(),
                IncludeTotalCount = true,
            });
            Check(result.Rows.All(e => e.Length == definition.Columns.Count), "every row has all the columns");
            Check(result.TotalCount == result.Rows.Count, "the total count is the number of rows");
            Check(result.Rows.All(e => e[definition.Columns.FindIndex(c => c.Name == "id")] != null), "every row has an id");
        }

        [Test]
        public async Task IDで1件を読むと一覧の行と同じ()
        {
            var list = await ListAsync("Invoice");
            if (list.Count == 0) Assert.Inconclusive("The test account has no invoice.");
            var first = list[0];
            var byId = await ListAsync("Invoice", Match("Id.Value", MatchComparison.Equal, Id(first)));
            Check(byId.Count == 1, "one invoice is read by its id");
            foreach (var name in new[] { "InvoiceNumber", "Subject", "RecipientName" })
            {
                Check(Field<TextFieldData>(byId[0], name)?.Value == Field<TextFieldData>(first, name)?.Value, name + " is the same");
            }
            Check(Field<NumberFieldData>(byId[0], "Total")?.Value == Field<NumberFieldData>(first, "Total")?.Value, "Total is the same");
            Check(Field<DateFieldData>(byId[0], "IssueDate")?.Value == Field<DateFieldData>(first, "IssueDate")?.Value, "IssueDate is the same");
            //無い ID は 0 件
            Check((await ListAsync("Invoice", Match("Id.Value", MatchComparison.Equal, "999999999999"))).Count == 0, "no invoice for an unknown id");
        }

        [Test]
        public async Task 二ページ目は全体の並びの続き()
        {
            var all = await ListAsync("Invoice");
            if (all.Count < 2) Assert.Inconclusive("The test account has less than 2 invoices.");
            var page0 = await ListAsync("Invoice", limit: 1, page: 0);
            var page1 = await ListAsync("Invoice", limit: 1, page: 1);
            Check(page0.Count == 1 && page1.Count == 1, "each page has one row");
            Check(Id(page0[0]) == Id(all[0]) && Id(page1[0]) == Id(all[1]), "the pages follow the order of the whole list");
        }

        [Test]
        public async Task 明細の表は請求書のitemsと同じ()
        {
            var invoices = await ListAsync("Invoice");
            var invoice = invoices.FirstOrDefault(e => Field<ListFieldData>(e, "Items")?.Children.Count > 0);
            if (invoice == null) Assert.Inconclusive("The test account has no invoice with lines.");
            var items = Field<ListFieldData>(invoice, "Items")!.Children;
            var lines = await ListAsync("InvoiceLine", Match("Invoice.Value", MatchComparison.Equal, Id(invoice)));
            lines = lines.OrderBy(e => Field<NumberFieldData>(e, "LineNumber")!.Value).ToList();
            Check(lines.Count == items.Count, "the number of lines");
            for (var i = 0; i < lines.Count; i++)
            {
                Check(Id(lines[i]) == Id(invoice) + ":" + (i + 1), $"the id of line {i + 1}");
                Check(Field<TextFieldData>(lines[i], "Name")?.Value == Field<TextFieldData>(items[i], "Name")?.Value, $"the name of line {i + 1}");
                Check(Field<NumberFieldData>(lines[i], "Price")?.Value == Field<NumberFieldData>(items[i], "Price")?.Value, $"the price of line {i + 1}");
            }
        }

        [Test]
        public async Task 書類のPDF()
        {
            var invoices = await ListAsync("Invoice", limit: 1);
            if (invoices.Count == 0) Assert.Inconclusive("The test account has no invoice.");
            var pdf = await LiveFixture.Connection.GetInvoicePdfAsync(long.Parse(Id(invoices[0])));
            Check(pdf != null && pdf.Length > 4 && Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF", "the invoice PDF starts with %PDF");
            Check(await LiveFixture.Connection.GetInvoicePdfAsync(999999999999) == null, "no PDF for an unknown id");
        }

        [Test]
        public async Task 認可したユーザー()
        {
            using var response = await LiveFixture.Connection.Client.SendAsync(HttpMethod.Get, "user/me", null, true);
            var root = response.Json!.RootElement;
            Check(root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.Number or JsonValueKind.String, "GET /user/me has an id");
            if (!string.IsNullOrEmpty(LiveFixture.Settings.ExpectedUserId))
                Check(root.GetProperty("id").ToString() == LiveFixture.Settings.ExpectedUserId, "the user is ExpectedUserId");
        }
    }
}
