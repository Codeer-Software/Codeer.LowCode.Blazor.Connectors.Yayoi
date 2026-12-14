using Codeer.LowCode.Blazor.Aggregation;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>集計 (本体の AggregateAsync)。Misoca に集計の API は無いので、一覧を読んでメモリで集計する。期待値はモックの中身から計算する。</summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockAggregateTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        List<JsonObject> Invoices => _h.Mock.Rows("invoices").Where(e => !e.IsInTrash()).ToList();

        [Test]
        public async Task 送り先ごとの件数と合計を表示名つきで()
        {
            var condition = new AggregateCondition("Invoice");
            condition.Groups.Add(new ValueGroup { Variable = "Contact.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Total.Value" });
            condition.SortConditions.Add(new AggregateSort { Target = AggregateSortTarget.Measure, Index = 1, IsDescending = true });

            var result = await _h.IO.AggregateAsync(condition);

            var contacts = _h.Mock.Rows("contacts").ToDictionary(e => e.IdText());
            var expected = Invoices.GroupBy(e => e.Text("contact_id")!)
                .Select(g => (Key: g.Key, Count: g.Count(), Sum: g.Sum(e => e.Number("body.total_amount_including_tax") ?? 0m)))
                .OrderByDescending(e => e.Sum).ToList();
            Assert.That(result.Rows.Select(e => Convert.ToString(e.Key(0), System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected.Select(e => e.Key)));
            Assert.That(result.Rows.Select(e => e.Keys[0].DisplayText), Is.EqualTo(expected.Select(e => contacts[e.Key].Text("recipient_name"))));
            Assert.That(result.Rows.Select(e => e.Number(0)!.Value), Is.EqualTo(expected.Select(e => (decimal)e.Count)));
            Assert.That(result.Rows.Select(e => e.Number(1)!.Value), Is.EqualTo(expected.Select(e => e.Sum)));
            Assert.That(result.TotalCount, Is.EqualTo(Invoices.Count));
        }

        [Test]
        public async Task 条件つきで月ごとの合計()
        {
            var condition = new AggregateCondition("Invoice") { Condition = Match("Contact.RecipientNotes.Value", MatchComparison.Like, "経理部") };
            condition.Groups.Add(new DateGroup { Variable = "IssueDate.Value", Bucket = DateBucket.Month });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Subtotal.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Max, Variable = "IssueDate.Value" });

            var result = await _h.IO.AggregateAsync(condition);

            var rows = Invoices.Where(e => e.Text("contact_id") == "3001").ToList();
            Assert.That(result.Rows, Has.Count.EqualTo(rows.Select(e => e.Text("issue_date")![..7]).Distinct().Count()));
            Assert.That(result.Rows.Sum(e => e.Number(0)!.Value), Is.EqualTo(rows.Sum(e => e.Number("body.total_amount") ?? 0m)));
            Assert.That(result.TotalCount, Is.EqualTo(rows.Count));
        }

        [Test]
        public async Task 軸なしの件数と平均と重ならない件数()
        {
            var condition = new AggregateCondition("Invoice");
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Avg, Variable = "Total.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.CountDistinct, Variable = "Contact.Value" });

            var row = (await _h.IO.AggregateAsync(condition)).Rows.Single();

            var totals = Invoices.Select(e => e.Number("body.total_amount_including_tax")!.Value).ToList();
            Assert.That(row.Number(0), Is.EqualTo(Invoices.Count));
            Assert.That(row.Number(1)!.Value, Is.EqualTo(totals.Average()).Within(0.0001m));
            Assert.That(row.Number(2), Is.EqualTo(Invoices.Select(e => e.Text("contact_id")).Distinct().Count()));
        }
    }
}
