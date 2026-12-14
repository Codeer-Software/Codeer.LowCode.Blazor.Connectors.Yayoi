using Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.PageObject;
using OpenQA.Selenium;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Scenario;

/// <summary>
/// 請求書 (Misoca の invoices): 一覧・検索・並び・ページング、詳細と明細、明細付きの作成・請求済 / 入金済への変更・ごみ箱、PDF。
/// 一覧と検索はモックの初期データ (mock-data.json。ごみ箱の INV-9999 を除く 4 件) を前提にする。作成した請求書はテストの中でごみ箱へ移す。
/// </summary>
public class InvoiceTest
{
    const string Table = "invoices";
    IWebDriver _driver = default!;

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup();

    [Test]
    public void 一覧は請求日の新しい順に3件ずつで_ごみ箱の請求書は出ない()
    {
        var page = OpenList();
        _driver.WaitUntil(() => Numbers(page).SequenceEqual(["INV-0004", "INV-0003", "INV-0002"]));
        page.List.Pager.Next.Click();
        _driver.WaitUntil(() => Numbers(page).SequenceEqual(["INV-0001"]));
    }

    [Test]
    public void 件名と請求の状態で検索し_請求書番号で並べ替えられる()
    {
        var page = OpenList();
        page.Search.Fields.Subject.Text.Edit("保守");
        page.Search.Search.Click();
        _driver.WaitUntil(() => Numbers(page).OrderBy(e => e, StringComparer.Ordinal).SequenceEqual(["INV-0001", "INV-0002"]));

        page = OpenList();
        page.Search.Fields.InvoiceStatus.Select.Edit("未請求");
        page.Search.Search.Click();
        _driver.WaitUntil(() => Numbers(page).OrderBy(e => e, StringComparer.Ordinal).SequenceEqual(["INV-0003", "INV-0004"]));

        //見出しで並べ替え (請求書番号の昇順)
        page = OpenList();
        _driver.WaitUntil(() => page.List.Items.Count == 3);
        SortHeader("請求書番号").Click();
        _driver.WaitUntil(() => Numbers(page).SequenceEqual(["INV-0001", "INV-0002", "INV-0003"]));
    }

    [Test]
    public void 詳細に明細が出て_作成の後に変えられない項目は表示だけになる()
    {
        var detail = OpenDetail("INV-0002");
        detail.Subject.Element.Text.Is("5月分 保守サービス・作業費");
        detail.RecipientName.Element.Text.Is("サンプル工業株式会社");
        _driver.WaitUntil(() => detail.Items.Items.Count == 2);
        detail.Items.Items.GetItem(0).Name.Element.Text.Is("保守サービス (月額)");
        detail.Items.Items.GetItem(1).Name.Element.Text.Is("作業費");
        detail.Items.Items.GetItem(1).Quantity.Element.Text.Is("3.5");
        //明細の行は足せない (作成の後は Misoca で変えられない)
        detail.Items.Element.FindElements(By.CssSelector("button[data-system='create']")).Count.Is(0);
        //請求・入金の状態は変えられる
        detail.InvoiceStatus.Element.FindElements(By.TagName("select")).Count.Is(1);
    }

    [Test]
    public void 明細2行の請求書を作り_請求済と入金済にして_ごみ箱へ移す()
    {
        var mock = WebDriverManager.Mock;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subject = "Selenium の請求書 " + suffix;
        var number = "SEL-" + suffix;

        //作成 (明細 2 行)
        OpenList();
        _driver.WaitUntil(() => _driver.FindElements(By.CssSelector("a[data-system='create']")).FirstOrDefault())!.Click();
        var create = _driver.AttachInvoiceDetailPage().Detail;
        create.InvoiceNumber.Input.Edit(number);
        create.IssueDate.Input.Edit(2026, 12, 1);
        create.Contact.Select.Edit("架空システム合同会社");
        create.Subject.Input.Edit(subject);
        create.Items.Create.Click();
        create.Items.Create.Click();
        _driver.WaitUntil(() => create.Items.Items.Count == 2);
        var first = create.Items.Items.GetItem(0);
        first.Name.Input.Edit("設計作業");
        first.Quantity.Input.Edit("2");
        first.UnitPrice.Input.Edit("15000");
        first.TaxType.Select.Edit("10%");
        var second = create.Items.Items.GetItem(1);
        second.Name.Input.Edit("交通費");
        second.Quantity.Input.Edit("1");
        second.UnitPrice.Input.Edit("1200");
        create.SubmitButton.Submit.Click();

        var row = _driver.WaitUntil(() => mock.FindRow(Table, "subject", subject))!;
        var id = MockServer.Text(row, "id")!;
        row["items"]!.AsArray().Select(e => MockServer.Text(e!.AsObject(), "name")).Is("設計作業", "交通費");
        MockServer.Text(row["items"]![0]!.AsObject(), "tax_type").Is("STANDARD_TAX_10");
        MockServer.Text(row, "contact_id").Is("3003");
        mock.Mock.Requests.Count(e => e.Method == "POST" && e.Path == "/api/v3/invoice").Is(1);

        //請求済にする
        var update = OpenDetail(number, subject);
        update.InvoiceStatus.Select.Edit("請求済");
        update.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => MockServer.Text(mock.FindRow(Table, "id", id)!, "invoice_status") == "1");

        //入金済にする (入金日を付けて)
        update = OpenDetail(number, subject);
        update.PaymentStatus.Select.Edit("入金済");
        update.LastPaidOn.Input.Edit(2026, 12, 20);
        update.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => MockServer.Text(mock.FindRow(Table, "id", id)!, "payment_status") == "1");
        MockServer.Text(mock.FindRow(Table, "id", id)!["invoice_payment_history"]!.AsObject(), "last_paid_on").Is("2026-12-20");

        //ごみ箱へ移す
        var trash = OpenDetail(number, subject);
        trash.TrashButton.Button.Click();
        _driver.ClickMessageBoxButton(0);
        _driver.WaitUntil(() => MockServer.Text(mock.FindRow(Table, "id", id)!, "trashed_at") != null);

        //一覧から消える
        var page = OpenList();
        page.Search.Fields.Subject.Text.Edit(subject);
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 0);
    }

    [Test]
    public void PDFを開ける()
    {
        var detail = OpenDetail("INV-0002");
        var href = _driver.WaitUntil(() => detail.PdfLink.Anchor.Element.GetAttribute("href"))!;
        href.EndsWith("api/yayoi/misoca/invoices/5002/pdf", StringComparison.Ordinal).IsTrue();
        var pdf = _driver.FetchBytes(href);
        Encoding.ASCII.GetString(pdf, 0, 5).Is("%PDF-");
    }

    InvoiceListPage OpenList()
    {
        WebDriverManager.Navigate("/Main/Invoice");
        return _driver.AttachInvoiceListPage();
    }

    IWebElement SortHeader(string label)
        => _driver.WaitUntil(() => _driver.FindElements(By.CssSelector("table > thead th.sortable")).FirstOrDefault(e => e.Text.Trim().StartsWith(label, StringComparison.Ordinal)))!;

    static List<string> Numbers(InvoiceListPage page)
        => Enumerable.Range(0, page.List.Items.Count).Select(i => page.List.Items.GetItem(i).InvoiceNumber.Element.Text).ToList();

    //一覧を件名か番号で絞って詳細を開く
    InvoiceDetailLayout OpenDetail(string? invoiceNumber, string? subject = null)
    {
        var page = OpenList();
        if (subject != null)
        {
            page.Search.Fields.Subject.Text.Edit(subject);
            page.Search.Search.Click();
            _driver.WaitUntil(() => page.List.Items.Count == 1);
        }
        else
        {
            _driver.WaitUntil(() => page.List.Items.Count > 0);
            while (!Numbers(page).Contains(invoiceNumber!)) page.List.Pager.Next.Click();
        }
        _driver.WaitUntil(() => Numbers(page).Contains(invoiceNumber!));
        var index = Numbers(page).IndexOf(invoiceNumber!);
        page.List.Items.GetItem(index).NavigateToDetail.Click();
        var detail = _driver.AttachInvoiceDetailPage().Detail;
        _driver.WaitUntil(() => detail.InvoiceNumber.Element.Text == invoiceNumber);
        return detail;
    }
}
