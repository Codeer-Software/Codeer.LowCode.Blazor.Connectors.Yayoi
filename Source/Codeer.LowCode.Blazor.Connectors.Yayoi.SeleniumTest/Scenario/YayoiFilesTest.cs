using Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.PageObject;
using Microsoft.Data.Sqlite;
using OpenQA.Selenium;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest.Scenario;

/// <summary>
/// 弥生販売のファイルの取込 (検査を通れば取込結果の表へ・誤りは行と列と理由・同じファイルは二度取り込まない) と、
/// 弥生販売の受注の取込ファイル・弥生会計 Next の仕訳のファイルの作成とダウンロード。
/// テストごとに伝票番号と日付を変えて、ほかのテストの取込と混ざらないようにする。
/// </summary>
public class YayoiFilesTest
{
    IWebDriver _driver = default!;
    readonly string _directory = Path.Combine(Path.GetTempPath(), "YayoiSeleniumTestFiles", Guid.NewGuid().ToString("N"));

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown()
    {
        WebDriverManager.FailedCleanup();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    [Test]
    public void 売上明細を取り込み_同じファイルは二度取り込まない()
    {
        var file = HanbaiFiles.Write(_directory, "sales.csv",
            HanbaiFiles.SalesRow("9101", 1, "20261105"),
            HanbaiFiles.SalesRow("9101", 2, "20261105", amount: "3000", over: new() { ["商品コード"] = "B-002", ["数量"] = "1", ["単価"] = "3000" }));

        var first = Import("売上明細", file);
        first.Status.Element.Text.Is("取込済");
        first.RecordCount.Element.Text.Is("2");
        WebDriverManager.Navigate("/Main/HanbaiSlipLine");
        var lines = _driver.AttachHanbaiSlipLineListPage();
        lines.Search.Fields.SlipNumber.Text.Edit("9101");
        lines.Search.Search.Click();
        _driver.WaitUntil(() => lines.List.Items.Count == 2);
        Enumerable.Range(0, 2).Select(i => lines.List.Items.GetItem(i).ProductCode.Element.Text).Is("A-001", "B-002");

        var second = Import("売上明細", file);
        second.Status.Element.Text.Is("エラー");
        second.Message.Element.Text.Contains("取り込み済み", StringComparison.Ordinal).IsTrue();
    }

    [Test]
    public void 誤りのあるファイルは取り込まずに行と列と理由を出す()
    {
        var file = HanbaiFiles.Write(_directory, "broken.csv",
            HanbaiFiles.SalesRow("9201", 1, "20261106"),
            HanbaiFiles.SalesRow("9201", 2, "20261106", amount: "abc"));

        var result = Import("売上明細", file);
        result.Status.Element.Text.Is("エラー");
        var message = result.Message.Element.Text;
        message.Contains("2 行目", StringComparison.Ordinal).IsTrue();
        message.Contains("26 列目", StringComparison.Ordinal).IsTrue();
        message.Contains("数として読めません", StringComparison.Ordinal).IsTrue();

        //取り込まれていない
        WebDriverManager.Navigate("/Main/HanbaiSlipLine");
        var lines = _driver.AttachHanbaiSlipLineListPage();
        lines.Search.Fields.SlipNumber.Text.Edit("9201");
        lines.Search.Search.Click();
        _driver.WaitUntil(() => lines.List.Items.Count == 0);
    }

    [Test]
    public void 受注から弥生販売の受注取込ファイルを作ってダウンロードできる()
    {
        //見本の受注 (Example/Data/main.sql の伝票番号 101。明細 2 行)
        var export = Prepare("受注取込ファイル", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1));
        export.Status.Element.Text.Is("作成済");
        export.RecordCount.Element.Text.Is("1");
        var content = HanbaiFiles.Decode(Download(export));
        var rows = content.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        rows.Length.Is(2);
        rows.All(e => e.Contains(",101,", StringComparison.Ordinal)).IsTrue();
        rows[0].Contains("A-001", StringComparison.Ordinal).IsTrue();
        rows[1].Contains("B-002", StringComparison.Ordinal).IsTrue();
    }

    [Test]
    public void 取り込んだ売上から仕訳を作ってダウンロードできる()
    {
        var file = HanbaiFiles.Write(_directory, "sales-journal.csv",
            HanbaiFiles.SalesRow("9301", 1, "20261020", amount: "11000", over: new() { ["数量"] = "1", ["単価"] = "11000" }));
        Import("売上明細", file).Status.Element.Text.Is("取込済");

        var export = Prepare("仕訳", new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 20));
        export.Status.Element.Text.Is("作成済");
        export.RecordCount.Element.Text.Is("1");
        var content = HanbaiFiles.Decode(Download(export));
        content.Contains("売掛金", StringComparison.Ordinal).IsTrue();
        content.Contains("売上高", StringComparison.Ordinal).IsTrue();
        content.Contains("11000", StringComparison.Ordinal).IsTrue();
        content.Contains("売上 9301", StringComparison.Ordinal).IsTrue();
    }

    [Test]
    public void 対応の無い課税区分の売上は仕訳にせず伝票と行を出す()
    {
        var file = HanbaiFiles.Write(_directory, "sales-unmapped.csv",
            HanbaiFiles.SalesRow("9401", 1, "20261021", taxCategory: "99"));
        Import("売上明細", file).Status.Element.Text.Is("取込済");

        var export = Prepare("仕訳", new DateOnly(2026, 10, 21), new DateOnly(2026, 10, 21));
        export.Status.Element.Text.Is("エラー");
        export.Message.Element.Text.Contains("売上 9401 の 1 行目: 課税区分 99", StringComparison.Ordinal).IsTrue();
        export.Element.FindElements(By.CssSelector("[data-name='DownloadLink'] a")).Any(e => e.Displayed).IsFalse();
    }

    [Test]
    public void 同じ伝票番号の売上でも取込と伝票の境目ごとに別の仕訳にする()
    {
        //1 つのファイルに同じ番号の伝票が 2 枚 (行番号が 1 に戻る所が境目)。別のファイルにも同じ番号の伝票
        var twoSlips = HanbaiFiles.Write(_directory, "sales-same-number.csv",
            HanbaiFiles.SalesRow("9501", 1, "20261023", amount: "1100", over: new() { ["数量"] = "1", ["単価"] = "1100" }),
            HanbaiFiles.SalesRow("9501", 1, "20261023", amount: "2200", over: new() { ["数量"] = "1", ["単価"] = "2200" }));
        var another = HanbaiFiles.Write(_directory, "sales-same-number-2.csv",
            HanbaiFiles.SalesRow("9501", 1, "20261023", amount: "3300", over: new() { ["数量"] = "1", ["単価"] = "3300" }));
        Import("売上明細", twoSlips).Status.Element.Text.Is("取込済");
        Import("売上明細", another).Status.Element.Text.Is("取込済");

        var export = Prepare("仕訳", new DateOnly(2026, 10, 23), new DateOnly(2026, 10, 23));
        export.Status.Element.Text.Is("作成済");
        export.RecordCount.Element.Text.Is("3");
        var content = HanbaiFiles.Decode(Download(export));
        foreach (var amount in new[] { "1100", "2200", "3300" }) content.Contains("," + amount + ",", StringComparison.Ordinal).IsTrue();
        content.Contains(",6600,", StringComparison.Ordinal).IsFalse();
    }

    [Test]
    public void 伝票の境目が決まらなかった売上は仕訳にせず行を出す()
    {
        //行番号は続いているのに伝票番号が変わる (取り込めるが伝票の境目は決まらない)
        var file = HanbaiFiles.Write(_directory, "sales-no-boundary.csv",
            HanbaiFiles.SalesRow("9551", 1, "20261024"),
            HanbaiFiles.SalesRow("9552", 2, "20261024"));
        Import("売上明細", file).Status.Element.Text.Is("取込済");

        var export = Prepare("仕訳", new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 24));
        export.Status.Element.Text.Is("エラー");
        var message = export.Message.Element.Text;
        message.Contains("売上 9551 の 1 行目: 取り込んだファイルで伝票の境目が決まらなかった", StringComparison.Ordinal).IsTrue();
        message.Contains("売上 9552 の 2 行目: 取り込んだファイルで伝票の境目が決まらなかった", StringComparison.Ordinal).IsTrue();
    }

    [Test]
    public async Task 保存の失敗の原文は開発時だけ出し本番は固定の文言とリクエストのIdにする()
    {
        var server = WebDriverManager.Server;
        //取り込んだ行を書くと DB が原文 (表の名前などを含む) の例外を出すようにする
        Execute(server.DatabasePath, "CREATE TRIGGER test_import_fails BEFORE INSERT ON hanbai_slip_lines WHEN NEW.slip_number = '9601' BEGIN SELECT RAISE(ABORT, 'secret-db-message hanbai_slip_lines'); END;");
        try
        {
            var file = HanbaiFiles.Write(_directory, "sales-db-error.csv", HanbaiFiles.SalesRow("9601", 1, "20261025"));

            //開発時 (このサーバー) は原文
            var development = Import("売上明細", file);
            development.Status.Element.Text.Is("エラー");
            development.Message.Element.Text.Contains("secret-db-message", StringComparison.Ordinal).IsTrue();
            var id = LastImportId(server.DatabasePath);

            //本番 (Development 以外) は原文を画面にもレコードにも出さない。同じ DB とファイルの置き場で、もう 1 つサーバーを起動する
            using var production = await AppServer.StartAsync(WebDriverManager.Mock.ConnectionString, settings: new Dictionary<string, string>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["ConnectionStrings__Main"] = $"Data Source={server.DatabasePath};",
                ["FileSystemStorages__0__Name"] = "Local",
                ["FileSystemStorages__0__Directory"] = Path.Combine(server.Root, "Storages"),
            }, readyPath: "/api/account/login_options");
            try
            {
                using var api = await ApiSession.LoginAsync(production.BaseUrl, "admin", "admin");
                var (isSucceeded, message) = await api.ImportAsync(id);
                isSucceeded.IsFalse();
                message.Contains("secret-db-message", StringComparison.Ordinal).IsFalse();
                message.Contains("サーバーでエラーが発生しました。(Id: ", StringComparison.Ordinal).IsTrue();
                var record = Scalar(server.DatabasePath, $"SELECT message FROM hanbai_imports WHERE id = {id}");
                record.Is(message);
                //原文はサーバーのログで引ける
                production.Log.Contains("secret-db-message", StringComparison.Ordinal).IsTrue();
            }
            catch
            {
                TestContext.Out.WriteLine(production.Log);
                throw;
            }
        }
        finally
        {
            Execute(server.DatabasePath, "DROP TRIGGER IF EXISTS test_import_fails;");
        }
    }

    [Test]
    public async Task 同時に取り込んでも同じ内容は一度だけ取り込む()
    {
        var server = WebDriverManager.Server;
        //同じ内容のファイルの取込のレコードを 2 つ作る (取り込む行を書くと失敗するようにして、ファイルだけ保存したレコードにする)
        var file = HanbaiFiles.Write(_directory, "sales-concurrent.csv",
            HanbaiFiles.SalesRow("9701", 1, "20261026"),
            HanbaiFiles.SalesRow("9701", 2, "20261026", amount: "3000", over: new() { ["数量"] = "1", ["単価"] = "3000" }));
        Execute(server.DatabasePath, "CREATE TRIGGER test_import_waits BEFORE INSERT ON hanbai_slip_lines WHEN NEW.slip_number = '9701' BEGIN SELECT RAISE(ABORT, 'not yet'); END;");
        string first, second;
        try
        {
            Import("売上明細", file).Status.Element.Text.Is("エラー");
            first = LastImportId(server.DatabasePath);
            Import("売上明細", file).Status.Element.Text.Is("エラー");
            second = LastImportId(server.DatabasePath);
        }
        finally
        {
            Execute(server.DatabasePath, "DROP TRIGGER IF EXISTS test_import_waits;");
        }

        //同じレコードと、同じ内容の別のレコードを同時に取り込む
        using var api = await ApiSession.LoginAsync(server.BaseUrl, "admin", "admin");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => api.ImportAsync(i % 2 == 0 ? first : second)));

        TestContext.Out.WriteLine(string.Join("\n", results.Select(e => $"{e.IsSucceeded} {e.Message}")));
        results.Count(e => e.IsSucceeded).Is(1);
        Scalar(server.DatabasePath, "SELECT COUNT(*) FROM hanbai_slip_lines WHERE slip_number = '9701'").Is("2");
        Scalar(server.DatabasePath, $"SELECT COUNT(*) FROM hanbai_imports WHERE id IN ({first}, {second}) AND status = '取込済'").Is("1");
        results.Where(e => !e.IsSucceeded).All(e => e.Message.Contains("取り込み済み", StringComparison.Ordinal)).IsTrue();
    }

    //取込の画面で種類とファイルを選んで「取込」を押し、結果 (状態) が出るまで待つ
    HanbaiImportDetailLayout Import(string kind, string file)
    {
        WebDriverManager.Navigate("/Main/HanbaiImport");
        _driver.WaitUntil(() => _driver.FindElements(By.CssSelector("a[data-system='create']")).FirstOrDefault())!.Click();
        var detail = _driver.AttachHanbaiImportDetailPage().Detail;
        detail.Kind.Select.Edit(kind);
        detail.File.Upload(file);
        _driver.WaitUntil(() => detail.File.HasFile);
        detail.ImportButton.Button.Click();
        _driver.WaitUntil(() => detail.Status.Element.Text is "取込済" or "エラー");
        return detail;
    }

    //ファイルの作成の画面で種類と期間を入れて「作成」を押し、結果 (状態) が出るまで待つ
    FileExportDetailLayout Prepare(string kind, DateOnly from, DateOnly to)
    {
        WebDriverManager.Navigate("/Main/FileExport");
        _driver.WaitUntil(() => _driver.FindElements(By.CssSelector("a[data-system='create']")).FirstOrDefault())!.Click();
        var detail = _driver.AttachFileExportDetailPage().Detail;
        detail.Kind.Select.Edit(kind);
        detail.DateFrom.Input.Edit(from.Year, from.Month, from.Day);
        detail.DateTo.Input.Edit(to.Year, to.Month, to.Day);
        detail.PrepareButton.Button.Click();
        _driver.WaitUntil(() => detail.Status.Element.Text is "作成済" or "エラー");
        return detail;
    }

    static string LastImportId(string database) => Scalar(database, "SELECT id FROM hanbai_imports ORDER BY id DESC LIMIT 1");

    static void Execute(string database, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    static string Scalar(string database, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    byte[] Download(FileExportDetailLayout export)
    {
        var href = _driver.WaitUntil(() => export.DownloadLink.Anchor.Element.GetAttribute("href"))!;
        href.Contains("api/yayoi/export/", StringComparison.Ordinal).IsTrue();
        return _driver.FetchBytes(href);
    }
}
