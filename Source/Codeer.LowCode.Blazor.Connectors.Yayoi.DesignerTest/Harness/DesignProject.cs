using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.DesignerTest.Harness
{
    /// <summary>
    /// テスト 1 つ分の一時フォルダ: 空のデザインプロジェクト (Misoca のデータソースだけ)。
    /// Misoca には送らない (接続文字列の値は作り物。表と列は固定の定義なので、デザイナが表を読むときも Misoca に問い合わせない)。
    /// </summary>
    public sealed class DesignProject : IDisposable
    {
        public const string DataSourceName = "Misoca";
        public const string AccessToken = "dummy-access-token";
        public const string ClientSecret = "dummy-client-secret";

        public string Root { get; }
        public string Directory { get; }
        public string ProjectFile => Path.Combine(Directory, "app.clprj");

        /// <summary>Source フォルダ (Source/&lt;テスト&gt;/bin/&lt;構成&gt;/&lt;TFM&gt;/ から 4 つ上)。</summary>
        public static string SourceDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        public DesignProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "YayoiDesignerTest", Guid.NewGuid().ToString("N"));
            //フォルダ名はデザイナのタイトル (": App") で開けたことを確かめるのに使う
            Directory = Path.Combine(Root, "App");
            System.IO.Directory.CreateDirectory(Directory);
            foreach (var folder in new[] { "Modules", "PageFrames", "Enums", "Resources" })
                System.IO.Directory.CreateDirectory(Path.Combine(Directory, folder));

            //Versions は Example/Design と同じにする (無いと、開くときにデザインの移行のモーダルが出る)
            var example = JsonNode.Parse(File.ReadAllText(Path.Combine(SourceDirectory, "Example", "Design", "app.clprj")))!;
            WriteJson("app.clprj", new JsonObject
            {
                ["OmitDefaultValues"] = true,
                ["Versions"] = example["Versions"]!.DeepClone(),
            });
            WriteJson("designer.settings.json", new JsonObject
            {
                ["DataSources"] = new JsonArray(new JsonObject
                {
                    ["Name"] = DataSourceName,
                    ["DataSourceType"] = "Connector",
                }),
                ["FileStorageNames"] = new JsonArray(),
            });
            //どの値も作り物 (アクセストークンを直接渡す使い方。Misoca には送らない)
            ConnectionString = $"Provider=Misoca;AccessToken={AccessToken}";
            WriteConnectionString(ConnectionString);
            WriteModule("Invoice");
        }

        /// <summary>正しい接続文字列。</summary>
        public string ConnectionString { get; }

        /// <summary>designer.settings.Development.json の Misoca の接続文字列を書く。</summary>
        public void WriteConnectionString(string connectionString)
            => WriteJson("designer.settings.Development.json", new JsonObject
            {
                ["ConnectionStrings"] = new JsonObject
                {
                    [DataSourceName] = connectionString,
                },
            });

        /// <summary>invoices を使うモジュール (Id のフィールドと件名だけ)。</summary>
        void WriteModule(string moduleName)
            => WriteJson(Path.Combine("Modules", moduleName + ".mod.json"), new JsonObject
            {
                ["Name"] = moduleName,
                ["DataSourceName"] = DataSourceName,
                ["DbTable"] = "invoices",
                ["Fields"] = new JsonArray(
                    new JsonObject
                    {
                        ["DbColumn"] = "id",
                        ["Name"] = "Id",
                        ["TypeFullName"] = "Codeer.LowCode.Blazor.Repository.Design.IdFieldDesign",
                    },
                    new JsonObject
                    {
                        ["DbColumn"] = "subject",
                        ["Name"] = "Subject",
                        ["TypeFullName"] = "Codeer.LowCode.Blazor.Repository.Design.TextFieldDesign",
                    }),
            });

        void WriteJson(string name, JsonNode node)
            => File.WriteAllText(Path.Combine(Directory, name), node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        /// <summary>前回開いていたタブの復元を止める。</summary>
        public void CleanIdeState()
        {
            var ide = Path.Combine(Directory, ".ide");
            if (System.IO.Directory.Exists(ide)) System.IO.Directory.Delete(ide, true);
        }

        public void Dispose()
        {
            try
            {
                if (System.IO.Directory.Exists(Root)) System.IO.Directory.Delete(Root, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
