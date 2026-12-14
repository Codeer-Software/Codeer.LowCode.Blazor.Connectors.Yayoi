using Codeer.LowCode.Blazor.SeleniumDrivers;
using OpenQA.Selenium;
using Selenium.StandardControls;
using Selenium.StandardControls.PageObjectUtility;
using Selenium.StandardControls.TestAssistant.GeneratorToolKit;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.PageObject
{
    //請求書 (Example/Design/Modules/Invoice.mod.json)。明細は親の items 列の一覧 (DocumentItem の行)
    public class InvoiceDetailLayout : ComponentBase
    {
        public TextFieldDriver InvoiceNumber => this.GetField("InvoiceNumber").Wait();
        public DateFieldDriver IssueDate => this.GetField("IssueDate").Wait();
        public SelectFieldDriver Contact => this.GetField("Contact").Wait();
        public TextFieldDriver RecipientName => this.GetField("RecipientName").Wait();
        public TextFieldDriver Subject => this.GetField("Subject").Wait();
        public SelectFieldDriver InvoiceStatus => this.GetField("InvoiceStatus").Wait();
        public SelectFieldDriver PaymentStatus => this.GetField("PaymentStatus").Wait();
        public DateFieldDriver LastPaidOn => this.GetField("LastPaidOn").Wait();
        public NumberFieldDriver TotalIncludingTax => this.GetField("TotalIncludingTax").Wait();
        public ListFieldDriver<DocumentItemListLayout> Items => this.GetField("Items").Wait();
        public AnchorTagFieldDriver PdfLink => this.GetField("PdfLink").Wait();
        public ButtonFieldDriver TrashButton => this.GetField("TrashButton").Wait();
        public SubmitButtonFieldDriver SubmitButton => this.GetField("SubmitButton").Wait();

        public InvoiceDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator InvoiceDetailLayout(ElementFinder finder) => finder.Find<InvoiceDetailLayout>();
    }

    //書類の明細の行 (列モードの一覧の行)
    public class DocumentItemListLayout : ListLayoutBase
    {
        public TextFieldDriver Name => this.GetField("Name").Wait();
        public NumberFieldDriver Quantity => this.GetField("Quantity").Wait();
        public NumberFieldDriver UnitPrice => this.GetField("UnitPrice").Wait();
        public SelectFieldDriver TaxType => this.GetField("TaxType").Wait();

        public DocumentItemListLayout(IWebElement element) : base(element) { }

        public static implicit operator DocumentItemListLayout(ElementFinder finder) => finder.Find<DocumentItemListLayout>();
    }

    public class InvoiceListLayout : ListLayoutBase
    {
        public TextFieldDriver InvoiceNumber => this.GetField("InvoiceNumber").Wait();
        public TextFieldDriver Subject => this.GetField("Subject").Wait();

        public InvoiceListLayout(IWebElement element) : base(element) { }

        public static implicit operator InvoiceListLayout(ElementFinder finder) => finder.Find<InvoiceListLayout>();
    }

    public class InvoiceSearchLayout : ComponentBase
    {
        public TextFieldSearchDriver Subject => this.GetField("Subject").Wait();
        public SelectFieldSearchDriver InvoiceStatus => this.GetField("InvoiceStatus").Wait();

        public InvoiceSearchLayout(IWebElement element) : base(element) { }

        public static implicit operator InvoiceSearchLayout(ElementFinder finder) => finder.Find<InvoiceSearchLayout>();
    }

    public class InvoiceDetailPage : DetailPage<InvoiceDetailLayout>
    {
        public InvoiceDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class InvoiceListPage : ListPage<InvoiceListLayout, InvoiceSearchLayout>
    {
        public InvoiceListPage(IWebDriver driver) : base(driver) { }
    }

    //取引先 (ContactGroup)。詳細に送り先の一覧 (Contacts) を出す
    public class ContactGroupDetailLayout : ComponentBase
    {
        public TextFieldDriver RecipientName => this.GetField("RecipientName").Wait();
        public ListFieldDriver<ContactListLayout> Contacts => this.GetField("Contacts").Wait();

        public ContactGroupDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator ContactGroupDetailLayout(ElementFinder finder) => finder.Find<ContactGroupDetailLayout>();
    }

    public class ContactGroupListLayout : ListLayoutBase
    {
        public TextFieldDriver RecipientName => this.GetField("RecipientName").Wait();

        public ContactGroupListLayout(IWebElement element) : base(element) { }

        public static implicit operator ContactGroupListLayout(ElementFinder finder) => finder.Find<ContactGroupListLayout>();
    }

    public class ContactGroupDetailPage : DetailPage<ContactGroupDetailLayout>
    {
        public ContactGroupDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class ContactGroupListPage : ListPage<ContactGroupListLayout, ComponentBase>
    {
        public ContactGroupListPage(IWebDriver driver) : base(driver) { }
    }

    //送り先 (Contact)。取引先はリンク
    public class ContactDetailLayout : ComponentBase
    {
        public IdFieldDriver Id => this.GetField("Id").Wait();
        public IWebElement ContactGroup => this.GetField("ContactGroup").Wait().Find();
        public TextFieldDriver RecipientNotes => this.GetField("RecipientNotes").Wait();

        public ContactDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator ContactDetailLayout(ElementFinder finder) => finder.Find<ContactDetailLayout>();
    }

    public class ContactListLayout : ListLayoutBase
    {
        public IdFieldDriver Id => this.GetField("Id").Wait();
        public TextFieldDriver RecipientNotes => this.GetField("RecipientNotes").Wait();

        public ContactListLayout(IWebElement element) : base(element) { }

        public static implicit operator ContactListLayout(ElementFinder finder) => finder.Find<ContactListLayout>();
    }

    public class ContactDetailPage : DetailPage<ContactDetailLayout>
    {
        public ContactDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class ContactListPage : ListPage<ContactListLayout, ComponentBase>
    {
        public ContactListPage(IWebDriver driver) : base(driver) { }
    }

    public static class MisocaPageExtensions
    {
        [PageObjectIdentify(UrlCompareType.Contains, "/Invoice/")]
        public static InvoiceDetailPage AttachInvoiceDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/Invoice/");
            return new InvoiceDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/Invoice")]
        public static InvoiceListPage AttachInvoiceListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/Invoice");
            return new InvoiceListPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.Contains, "/ContactGroup/")]
        public static ContactGroupDetailPage AttachContactGroupDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/ContactGroup/");
            return new ContactGroupDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/ContactGroup")]
        public static ContactGroupListPage AttachContactGroupListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/ContactGroup");
            return new ContactGroupListPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.Contains, "/Contact/")]
        public static ContactDetailPage AttachContactDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/Contact/");
            return new ContactDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/Contact")]
        public static ContactListPage AttachContactListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/Contact");
            return new ContactListPage(driver);
        }
    }
}
