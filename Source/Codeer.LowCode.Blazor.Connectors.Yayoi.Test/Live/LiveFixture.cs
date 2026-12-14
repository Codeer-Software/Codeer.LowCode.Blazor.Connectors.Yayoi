using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.SystemSettings;
using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Live
{
    /// <summary>
    /// 実物の Misoca を相手にしたテストの準備 (Docs/TestEnvironment.md)。
    /// 接続先は環境変数 ConnectionStrings__Misoca (コネクターの接続文字列の全体)。無ければこの名前空間のテストは Ignore。
    /// 書き込み (請求書を 1 件作ってごみ箱へ移す) は、MisocaTest__AllowWrite=1 と検証用の送り先 MisocaTest__ContactId と、接続文字列の ExpectedUserId があるときだけ。
    /// 実物の値 (ID・名前・金額・トークン) は期待値にもログにも出さない (プログラムの中で比べて合否だけを出す)。値の形は LiveDiagnosticTest が伏せて出す。
    /// </summary>
    [SetUpFixture]
    public class LiveFixture
    {
        const string ConnectionStringVariable = "ConnectionStrings__Misoca";
        const string AllowWriteVariable = "MisocaTest__AllowWrite";
        const string ContactIdVariable = "MisocaTest__ContactId";

        sealed class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("U1");
        }

        //OneTimeSetUp で作る (この名前空間のテストが共有する)
        static MisocaConnection? _connection;
        static MisocaConnector? _connector;
        static ModuleDataIO? _io;

        internal static MisocaConnection Connection => _connection ?? throw new InvalidOperationException("The live fixture is not set up.");
        internal static MisocaConnector Connector => _connector ?? throw new InvalidOperationException("The live fixture is not set up.");
        /// <summary>偽物のテストと同じモジュール (MockHarness のデザイン。データソース名 "MI") を実物の Misoca につないだもの。</summary>
        internal static ModuleDataIO IO => _io ?? throw new InvalidOperationException("The live fixture is not set up.");
        internal static MisocaConnectionSettings Settings => Connection.Settings;

        [OneTimeSetUp]
        public void SetUp()
        {
            var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
            if (string.IsNullOrWhiteSpace(connectionString)) Assert.Ignore($"{ConnectionStringVariable} is not set. The tests against a real Misoca are skipped.");

            var settings = MisocaConnectionSettings.FromDataSource(new DataSource { Name = MockHarness.DataSourceName, DataSourceType = DataSourceType.Connector, ConnectionString = connectionString })
                ?? throw new InvalidOperationException($"{ConnectionStringVariable} is not a Misoca connection string (Provider=Misoca;...).");
            settings.Validate();
            _connection = new MisocaConnection(settings);
            _connector = new MisocaConnector(_connection);
            var design = MockHarness.CreateDesign();
            MockHarness.AdjustDesign(design);
            _io = new ModuleDataIO(design, new Auth(), new TestDbAccessor(_connector), null!);
        }

        /// <summary>
        /// 書き込みのテストをしてよいか。印 (MisocaTest__AllowWrite=1)・検証用の送り先・ExpectedUserId (検証用でないアカウントに書かないため) が全部あるときだけ。
        /// 無ければ理由を付けて Ignore。
        /// </summary>
        internal static long RequireWrite()
        {
            if (Environment.GetEnvironmentVariable(AllowWriteVariable) != "1") Assert.Ignore($"{AllowWriteVariable} is not 1. The write tests against a real Misoca are skipped.");
            if (string.IsNullOrWhiteSpace(Settings.ExpectedUserId)) Assert.Ignore("The connection string has no ExpectedUserId. The write tests need it so that nothing is written to an account other than the test account.");
            var text = Environment.GetEnvironmentVariable(ContactIdVariable);
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var contactId) || contactId <= 0)
                Assert.Ignore($"{ContactIdVariable} (the id of the contact for the tests) is not set.");
            return contactId;
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            _connection = null;
            _connector = null;
            _io = null;
        }
    }
}
