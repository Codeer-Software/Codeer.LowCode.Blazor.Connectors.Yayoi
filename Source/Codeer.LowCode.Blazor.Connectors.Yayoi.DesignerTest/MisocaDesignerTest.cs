using Codeer.LowCode.Blazor.Connectors.Yayoi.DesignerTest.Drivers;
using Codeer.LowCode.Blazor.Connectors.Yayoi.DesignerTest.Harness;
using System.Diagnostics;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.DesignerTest
{
    /// <summary>
    /// デザイナ (Example/LowCodeApp.Designer) を起動して、Misoca のデータソースの結線を確かめる:
    /// 固定の表がデザイナに見える・表からモジュールを作れる・接続文字列の誤りはデザインチェックで 1 件 (シークレットを出さない)・AI 用の仕様ドキュメントの書き出し。
    /// Misoca には送らない (接続文字列の値は作り物。表の定義は固定なので問い合わせない)。
    /// </summary>
    [NonParallelizable]
    public class MisocaDesignerTest
    {
        const string DataSource = DesignProject.DataSourceName;
        static readonly TimeSpan LaunchLimit = TimeSpan.FromSeconds(120);
        static readonly TimeSpan Timeout = DesignerDriver.DefaultTimeout;

        static readonly string[] Tables =
        {
            "contact_groups", "contacts", "dealing_items", "invoices", "estimates", "delivery_slips",
            "invoice_items", "estimate_items", "delivery_slip_items",
        };

        DesignProject _project = null!;
        readonly List<DesignerDriver> _designers = new();

        [SetUp]
        public void SetUp()
        {
            _project = new DesignProject();
        }

        [TearDown]
        public void TearDown()
        {
            //このテストが起動したデザイナだけを止める
            foreach (var designer in _designers) designer.Dispose();
            _designers.Clear();
            _project.Dispose();
        }

        DesignerDriver Launch()
        {
            _project.CleanIdeState();
            var designer = DesignerDriver.Launch(_project.ProjectFile, LaunchLimit);
            _designers.Add(designer);
            designer.SuspendFileWatcher();
            //開いた直後の非同期の処理が落ち着くのを待つ
            Thread.Sleep(2000);
            return designer;
        }

        [Test]
        public void 正しい接続文字列ならMisocaの表が見えてデザインチェックに何も出ない()
        {
            var designer = Launch();
            Assert.That(designer.GetOtherVisibleWindows(), Is.Empty, "開いたときにモーダルは出ない");
            Assert.That(designer.GetTables(DataSource).Select(e => e.Name), Is.EquivalentTo(Tables));
            var invoices = designer.GetTables(DataSource).Single(e => e.Name == "invoices");
            Assert.That(invoices.Columns.Select(e => e.Name), Does.Contain("id").And.Contain("items").And.Contain("lock_version").And.Contain("invoice_status"));

            var check = designer.RunDesignCheck();
            foreach (var e in check) TestContext.WriteLine("デザインチェック: " + e);
            Assert.That(check, Is.Empty);
            Assert.That(designer.GetOtherVisibleWindows(), Is.Empty);
        }

        [Test]
        public void 表からモジュールを作れて_作ったモジュールでデザインチェックに何も出ない()
        {
            var designer = Launch();
            designer.CreateModuleFromTable("Contact", DataSource, "contacts");
            Assert.That(designer.GetModuleNames(), Does.Contain("Contact"));

            using var design = designer.GetModuleDesign("Contact");
            Assert.That(design.RootElement.GetProperty("DbTable").GetString(), Is.EqualTo("contacts"));
            var columns = design.RootElement.GetProperty("Fields").EnumerateArray()
                .Where(e => e.TryGetProperty("DbColumn", out _)).Select(e => e.GetProperty("DbColumn").GetString()).ToList();
            Assert.That(columns, Does.Contain("id").And.Contain("contact_group_id").And.Contain("recipient_name"));

            var check = designer.RunDesignCheck();
            foreach (var e in check) TestContext.WriteLine("デザインチェック: " + e);
            Assert.That(check, Is.Empty);
            Assert.That(designer.GetOtherVisibleWindows(), Is.Empty);
        }

        //両方書いた / トークンのファイルが無い / http の外部の宛先
        [TestCase(";ClientId=dummy-client;ClientSecret=" + DesignProject.ClientSecret, "AccessToken")]
        [TestCase(null, "TokenFile")]
        [TestCase(";BaseUrl=http://misoca.example.com", "BaseUrl")]
        public void 接続文字列が誤りでも開けてデザインチェックに接続文字列の誤りが1件出る(string? append, string item)
        {
            var connectionString = append == null
                ? $"Provider=Misoca;ClientId=dummy-client;ClientSecret={DesignProject.ClientSecret}"
                : _project.ConnectionString + append;
            _project.WriteConnectionString(connectionString);
            var designer = Launch();
            Assert.That(designer.HasExited, Is.False, "プロジェクトを開ける");
            Assert.That(designer.GetOtherVisibleWindows(), Is.Empty, "開いたときにモーダルは出ない");
            //コネクターを作らないので表は見えない
            Assert.That(designer.GetTables(DataSource), Is.Empty);

            var check = designer.RunDesignCheck();
            foreach (var e in check) TestContext.WriteLine("デザインチェック: " + e);
            var errors = check.Where(e => e.StartsWith("AppSettingsDesignCheckInfo : " + SettingsErrorPrefix(DataSource), StringComparison.Ordinal)
                || e.StartsWith("AppSettingsDesignCheckInfo : " + SettingsErrorPrefixEnglish(DataSource), StringComparison.Ordinal)).ToList();
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0], Does.Contain(item));
            foreach (var e in check)
            {
                Assert.That(e, Does.Not.Contain(DesignProject.ClientSecret), "シークレットを出さない");
                Assert.That(e, Does.Not.Contain(DesignProject.AccessToken), "トークンを出さない");
            }

            //出力の一覧の行をダブルクリックしても、エラーにならない (全体設定のタブが開く)
            var rows = designer.RunDesignCheckToOutput(check.Count);
            foreach (var e in rows) TestContext.WriteLine($"出力の一覧: [{e.CheckerType}] [{e.Position}] {e.Detail}");
            var index = rows.FindIndex(e => e.Detail.StartsWith(SettingsErrorPrefix(DataSource), StringComparison.Ordinal) || e.Detail.StartsWith(SettingsErrorPrefixEnglish(DataSource), StringComparison.Ordinal));
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            Assert.That(rows[index].CheckerType, Is.EqualTo("AppSettings"));
            designer.DoubleClickOutputRow(index);
            designer.WaitFor(designer.IsAppSettingsEditorOpen, Timeout, "app settings editor opened");
            Thread.Sleep(1000);
            Assert.That(designer.HasExited, Is.False);
            Assert.That(designer.GetOtherVisibleWindows(), Is.Empty, "ダブルクリックでエラーのモーダルが出ない");
        }

        [Test]
        public void ai_refreshがMisocaの仕様ドキュメントを書き出す()
        {
            var outDir = Path.Combine(_project.Root, "ai");
            var resultFile = Path.Combine(_project.Root, "ai-refresh.json");
            var start = new ProcessStartInfo(DesignerDriver.ExePath) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "ai-refresh", _project.Directory, "--out-dir", outDir, "--out", resultFile }) start.ArgumentList.Add(arg);
            using (var process = Process.Start(start)!)
            {
                if (!process.WaitForExit(120_000))
                {
                    process.Kill(true);
                    Assert.Fail("ai-refresh did not finish within 120 seconds.");
                }
                Assert.That(process.ExitCode, Is.EqualTo(0), File.Exists(resultFile) ? File.ReadAllText(resultFile) : "no result");
            }

            var spec = Path.Combine(outDir, "_specs", "Misoca.md");
            Assert.That(File.Exists(spec), Is.True);
            var expected = File.ReadAllText(Path.Combine(DesignProject.SourceDirectory, "Codeer.LowCode.Blazor.Connectors.Yayoi.Designer", "SpecDocs", "Misoca.md"));
            Assert.That(File.ReadAllText(spec).ReplaceLineEndings(), Is.EqualTo(expected.ReplaceLineEndings()));
        }

        static string SettingsErrorPrefix(string dataSource)
            => $"Misoca のデータソース '{dataSource}' の接続文字列に誤りがあります: ";

        static string SettingsErrorPrefixEnglish(string dataSource)
            => $"The connection string of the Misoca data source '{dataSource}' is invalid: ";
    }
}
