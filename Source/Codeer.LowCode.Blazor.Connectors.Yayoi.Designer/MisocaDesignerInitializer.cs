using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.DesignLogic.Check;
using Codeer.LowCode.Blazor.Designer.Extensibility;
using Codeer.LowCode.Blazor.SystemSettings;
using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Designer
{
    /// <summary>
    /// Misoca のデータソースのデザイナ側の結線。表と列は固定 (<see cref="MisocaTables"/>) なので、メタ情報のファイルと更新のメニューは無い。
    /// </summary>
    public static class MisocaDesignerInitializer
    {
        const string Prefix = "Codeer.LowCode.Blazor.Connectors.Yayoi.Designer.SpecDocs.";

        static bool IsJapanese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

        /// <summary>
        /// Misoca のモジュールを設計するための AI 用の仕様ドキュメントを登録する (ai-refresh が _specs/Misoca.md に書き出す)。
        /// デザイナのアプリの OnStartup で、base.OnStartup(e) より前に呼ぶ。
        /// </summary>
        public static void Initialize(DesignerEnvironment designerEnvironment)
        {
            var assembly = typeof(MisocaDesignerInitializer).Assembly;
            foreach (var name in assembly.GetManifestResourceNames()
                         .Where(e => e.StartsWith(Prefix, StringComparison.Ordinal) && e.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(e => e, StringComparer.Ordinal))
            {
                SpecDocCatalog.RegisterEmbedded(assembly, name);
            }
        }

        /// <summary>
        /// デザインチェック (Misoca のデータソースの接続文字列の誤り) を足す。デザイナのアプリの OnStartup で、base.OnStartup(e) の後に呼ぶ。
        /// </summary>
        public static void Setup(DesignerEnvironment designerEnvironment)
            => designerEnvironment.AddCustomDesignCheckHandler(() => CheckSettings(designerEnvironment));

        //モジュールが使う Misoca のデータソースの接続文字列に誤りがあれば伝える
        //(コネクターを作らないので、本体のチェックは「テーブルが存在しません」とだけ言い、何を直せばよいかが分からない)
        static List<DesignCheckInfo> CheckSettings(DesignerEnvironment environment)
        {
            var result = new List<DesignCheckInfo>();
            var used = environment.GetDesignData().Modules.ToList().Select(e => e.DataSourceName).ToHashSet();
            foreach (var dataSource in environment.GetDesignerSettings().DataSources)
            {
                if (!used.Contains(dataSource.Name)) continue;
                if (!IsMisoca(dataSource, out var error) || error == null) continue;
                result.Add(new AppSettingsDesignCheckInfo
                {
                    Message = IsJapanese
                        ? $"Misoca のデータソース '{dataSource.Name}' の接続文字列に誤りがあります: {error}"
                        : $"The connection string of the Misoca data source '{dataSource.Name}' is invalid: {error}",
                });
            }
            return result;
        }

        //Misoca のデータソースか (ConnectionString が Provider=Misoca)。接続文字列が誤っていれば error に理由 (検証の文言。シークレットは入らない)
        static bool IsMisoca(DataSource dataSource, out string? error)
        {
            error = null;
            try
            {
                var settings = MisocaConnectionSettings.FromDataSource(dataSource);
                if (settings == null) return false;
                settings.Validate();
                return true;
            }
            catch (MisocaException e)
            {
                error = e.Message;
                return true;
            }
        }

        /// <summary>
        /// デザイナ用のコネクター (IDbAccessorFactory の実装で DbAccessor の Connectors に渡す)。Misoca のデータソースごとに 1 つ。
        /// 例: <c>new DbAccessor(dataSources) { Connectors = MisocaDesignerInitializer.CreateConnectors(dataSources) }</c>。
        /// 表の定義は固定なので、デザイナが表と列を読むときに Misoca には問い合わせない。
        /// 接続文字列が誤っているデータソースは飛ばす (例外にするとプロジェクトを開いた時点でデザイナが止まる。誤りはデザインチェックで伝える)。
        /// </summary>
        public static IDataSourceConnector[] CreateConnectors(IEnumerable<DataSource> dataSources)
        {
            var list = new List<IDataSourceConnector>();
            foreach (var dataSource in dataSources)
            {
                if (!IsMisoca(dataSource, out var error) || error != null) continue;
                list.AddRange(MisocaConnection.FromDataSources([dataSource]).Select(e => new MisocaConnector(e)));
            }
            return list.ToArray();
        }
    }
}
