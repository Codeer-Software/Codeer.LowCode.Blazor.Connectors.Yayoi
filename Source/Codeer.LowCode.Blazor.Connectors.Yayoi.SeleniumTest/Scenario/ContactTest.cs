using Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.PageObject;
using OpenQA.Selenium;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Scenario;

/// <summary>取引先 (contact_groups) と送り先 (contacts): 非表示の取引先は出ない・取引先の詳細に送り先の一覧・送り先から取引先へのリンク。</summary>
public class ContactTest
{
    IWebDriver _driver = default!;

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup();

    [Test]
    public void 取引先の詳細に送り先の一覧が出る_非表示の取引先は一覧に出ない()
    {
        WebDriverManager.Navigate("/Main/ContactGroup");
        var page = _driver.AttachContactGroupListPage();
        _driver.WaitUntil(() => Names(page).SequenceEqual(["サンプル工業株式会社", "架空システム合同会社"]));

        page.List.Items.GetItem(0).NavigateToDetail.Click();
        var detail = _driver.AttachContactGroupDetailPage().Detail;
        _driver.WaitUntil(() => detail.RecipientName.Element.Text == "サンプル工業株式会社");
        _driver.WaitUntil(() => detail.Contacts.Items.Count == 2);
        Enumerable.Range(0, 2).Select(i => detail.Contacts.Items.GetItem(i).Id.Element.Text).Is("3001", "3002");
    }

    [Test]
    public void 送り先の詳細に取引先がリンクで出る()
    {
        WebDriverManager.Navigate("/Main/Contact");
        var page = _driver.AttachContactListPage();
        _driver.WaitUntil(() => page.List.Items.Count == 3);
        var index = Enumerable.Range(0, 3).First(i => page.List.Items.GetItem(i).Id.Element.Text == "3003");
        page.List.Items.GetItem(index).NavigateToDetail.Click();
        var detail = _driver.AttachContactDetailPage().Detail;
        _driver.WaitUntil(() => detail.Id.Element.Text == "3003");
        _driver.WaitUntil(() => detail.ContactGroup.Text.Contains("架空システム合同会社", StringComparison.Ordinal));
    }

    static List<string> Names(ContactGroupListPage page)
        => Enumerable.Range(0, page.List.Items.Count).Select(i => page.List.Items.GetItem(i).RecipientName.Element.Text).ToList();
}
