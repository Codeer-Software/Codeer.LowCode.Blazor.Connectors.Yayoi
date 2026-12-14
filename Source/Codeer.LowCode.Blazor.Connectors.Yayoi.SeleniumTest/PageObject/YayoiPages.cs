using Codeer.LowCode.Blazor.SeleniumDrivers;
using OpenQA.Selenium;
using Selenium.StandardControls;
using Selenium.StandardControls.PageObjectUtility;
using Selenium.StandardControls.TestAssistant.GeneratorToolKit;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.PageObject
{
    //弥生販売のファイルの取込 (Example/Design/Modules/HanbaiImport.mod.json)
    public class HanbaiImportDetailLayout : ComponentBase
    {
        public SelectFieldDriver Kind => this.GetField("Kind").Wait();
        public FileFieldDriver File => this.GetField("File").Wait();
        public TextFieldDriver Status => this.GetField("Status").Wait();
        public NumberFieldDriver RecordCount => this.GetField("RecordCount").Wait();
        public TextFieldDriver Message => this.GetField("Message").Wait();
        public ButtonFieldDriver ImportButton => this.GetField("ImportButton").Wait();

        public HanbaiImportDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator HanbaiImportDetailLayout(ElementFinder finder) => finder.Find<HanbaiImportDetailLayout>();
    }

    //弥生へ渡すファイルの作成 (FileExport)
    public class FileExportDetailLayout : ComponentBase
    {
        public SelectFieldDriver Kind => this.GetField("Kind").Wait();
        public DateFieldDriver DateFrom => this.GetField("DateFrom").Wait();
        public DateFieldDriver DateTo => this.GetField("DateTo").Wait();
        public TextFieldDriver Status => this.GetField("Status").Wait();
        public NumberFieldDriver RecordCount => this.GetField("RecordCount").Wait();
        public TextFieldDriver Message => this.GetField("Message").Wait();
        public ButtonFieldDriver PrepareButton => this.GetField("PrepareButton").Wait();
        public AnchorTagFieldDriver DownloadLink => this.GetField("DownloadLink").Wait();

        public FileExportDetailLayout(IWebElement element) : base(element) { }

        public static implicit operator FileExportDetailLayout(ElementFinder finder) => finder.Find<FileExportDetailLayout>();
    }

    //取り込んだ受注・売上の明細 (HanbaiSlipLine)
    public class HanbaiSlipLineListLayout : ListLayoutBase
    {
        public TextFieldDriver SlipNumber => this.GetField("SlipNumber").Wait();
        public TextFieldDriver ProductCode => this.GetField("ProductCode").Wait();

        public HanbaiSlipLineListLayout(IWebElement element) : base(element) { }

        public static implicit operator HanbaiSlipLineListLayout(ElementFinder finder) => finder.Find<HanbaiSlipLineListLayout>();
    }

    public class HanbaiSlipLineSearchLayout : ComponentBase
    {
        public TextFieldSearchDriver SlipNumber => this.GetField("SlipNumber").Wait();

        public HanbaiSlipLineSearchLayout(IWebElement element) : base(element) { }

        public static implicit operator HanbaiSlipLineSearchLayout(ElementFinder finder) => finder.Find<HanbaiSlipLineSearchLayout>();
    }

    public class HanbaiImportDetailPage : DetailPage<HanbaiImportDetailLayout>
    {
        public HanbaiImportDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class FileExportDetailPage : DetailPage<FileExportDetailLayout>
    {
        public FileExportDetailPage(IWebDriver driver) : base(driver) { }
    }

    public class HanbaiSlipLineListPage : ListPage<HanbaiSlipLineListLayout, HanbaiSlipLineSearchLayout>
    {
        public HanbaiSlipLineListPage(IWebDriver driver) : base(driver) { }
    }

    public static class YayoiPageExtensions
    {
        [PageObjectIdentify(UrlCompareType.Contains, "/HanbaiImport/")]
        public static HanbaiImportDetailPage AttachHanbaiImportDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/HanbaiImport/");
            return new HanbaiImportDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.Contains, "/FileExport/")]
        public static FileExportDetailPage AttachFileExportDetailPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.Contains, "/FileExport/");
            return new FileExportDetailPage(driver);
        }

        [PageObjectIdentify(UrlCompareType.IgnoreQueryEndsWith, "/HanbaiSlipLine")]
        public static HanbaiSlipLineListPage AttachHanbaiSlipLineListPage(this IWebDriver driver)
        {
            driver.WaitForUrl(UrlCompareType.IgnoreQueryEndsWith, "/HanbaiSlipLine");
            return new HanbaiSlipLineListPage(driver);
        }
    }
}
