using OpenQA.Selenium;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Scenario;

/// <summary>
/// Misoca の最初の認可 (Home のリンク → モックの認可 → 戻り先) と、権限の無いユーザー (sales / sales。役割が営業) の扱い。
/// 管理者の認可は ScenarioSetUp (WebDriverManager.StartAsync) で済ませている。営業のユーザーは別の Chrome でログインする。
/// </summary>
public class AuthorizationTest
{
    IWebDriver _driver = default!;
    IWebDriver? _sales;

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown()
    {
        WebDriverManager.FailedCleanup(_sales ?? _driver, WebDriverManager.Server);
        _sales?.Quit();
        _sales?.Dispose();
        _sales = null;
    }

    [Test]
    public void 管理者の認可でトークンのファイルができ_Homeに認可のリンクがある()
    {
        File.Exists(WebDriverManager.TokenFile).IsTrue();
        WebDriverManager.Navigate("/Main");
        var link = _driver.WaitUntil(() => _driver.FindElements(By.CssSelector("a")).FirstOrDefault(e => e.Text.Contains("Misoca の認可", StringComparison.Ordinal)))!;
        link.GetAttribute("href")!.EndsWith("api/yayoi/misoca/authorize", StringComparison.Ordinal).IsTrue();
    }

    [Test]
    public void 戻り先のstateが違えばトークンに換えない()
    {
        var before = File.ReadAllText(WebDriverManager.TokenFile);
        var (status, body) = _driver.Fetch(WebDriverManager.BaseUrl + "/api/yayoi/misoca/callback?code=dummy&state=wrong");
        status.Is(200L);
        body.Contains("認可をやり直してください", StringComparison.Ordinal).IsTrue();
        File.ReadAllText(WebDriverManager.TokenFile).Is(before);
    }

    [Test]
    public void 営業のユーザーは請求書とPDFを読めず_認可もできない()
    {
        _sales = WebDriverManager.CreateChrome();
        _sales.Url = WebDriverManager.BaseUrl;
        _sales.AttachLoginForm().Login("sales", "sales");
        _sales.WaitUntil(() => !_sales.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase));
        WebDriverManager.WaitLoading(_sales);

        _sales.Fetch(WebDriverManager.BaseUrl + "/api/yayoi/misoca/invoices/5002/pdf").Status.Is(404L);
        _sales.Fetch(WebDriverManager.BaseUrl + "/api/yayoi/misoca/authorize").Status.Is(403L);

        //取込の画面 (SQLite のモジュール) は読める
        WebDriverManager.Navigate(_sales, WebDriverManager.BaseUrl, "/Main/HanbaiSlipLine");
        _sales.WaitUntil(() => _sales.FindElements(By.CssSelector("div[data-system='list-field']")).Count == 1);
    }
}
