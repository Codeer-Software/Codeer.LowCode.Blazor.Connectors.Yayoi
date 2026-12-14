using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.SystemSettings;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>接続文字列の読み方と誤りの扱い (誤りは既定値にせず例外・文言に秘密を出さない)。</summary>
    [SetUICulture("en-US")]
    public class SettingsTest
    {
        const string Secret = "fake-secret-value-should-not-appear";

        static DataSource Source(string connectionString, string name = "MI")
            => new() { Name = name, DataSourceType = DataSourceType.Connector, ConnectionString = connectionString };

        static MisocaConnectionSettings Read(string connectionString) => MisocaConnectionSettings.FromDataSource(Source(connectionString))!;

        [Test]
        public void 既定値とトークン()
        {
            var settings = Read("Provider=Misoca;AccessToken=abc");
            Assert.That(settings.Name, Is.EqualTo("MI"));
            Assert.That(settings.BaseUrl, Is.EqualTo("https://app.misoca.jp"));
            Assert.That(settings.AccessToken, Is.EqualTo("abc"));
            Assert.That(settings.MaxRows, Is.EqualTo(5000));
            Assert.That(settings.TimeoutSeconds, Is.EqualTo(100));
            Assert.That(settings.UsesTokenFile, Is.False);
            Assert.DoesNotThrow(settings.Validate);
        }

        [Test]
        public void Providerが違えばnull()
        {
            Assert.That(MisocaConnectionSettings.FromDataSource(Source("Provider=Kintone;AccessToken=abc")), Is.Null);
            Assert.That(MisocaConnectionSettings.FromDataSource(Source("Data Source=test.db")), Is.Null);
            Assert.That(MisocaConnectionSettings.FromDataSource(Source("provider=misoca;AccessToken=abc")), Is.Not.Null);
        }

        [Test]
        public void トークンファイルの使い方()
        {
            var file = Path.Combine(Path.GetTempPath(), "misoca-token.json");
            var settings = Read($"Provider=Misoca;ClientId=cid;ClientSecret={Secret};TokenFile={file};ExpectedUserId=123;MaxRows=10;TimeoutSeconds=5");
            Assert.That(settings.UsesTokenFile, Is.True);
            Assert.That(settings.ExpectedUserId, Is.EqualTo("123"));
            Assert.That(settings.MaxRows, Is.EqualTo(10));
            Assert.That(settings.TimeoutSeconds, Is.EqualTo(5));
            Assert.DoesNotThrow(settings.Validate);
        }

        [TestCase("Provider=Misoca", "either AccessToken")]
        [TestCase("Provider=Misoca;AccessToken=a;ClientId=c;ClientSecret=" + Secret + ";TokenFile=C:\\t.json", "either AccessToken")]
        [TestCase("Provider=Misoca;ClientId=c;ClientSecret=" + Secret, "required together")]
        [TestCase("Provider=Misoca;ClientId=c;TokenFile=C:\\t.json", "required together")]
        [TestCase("Provider=Misoca;ClientId=c;ClientSecret=" + Secret + ";TokenFile=token.json", "absolute path")]
        [TestCase("Provider=Misoca;AccessToken=" + Secret + ";BaseUrl=http://misoca.example.test", "https")]
        [TestCase("Provider=Misoca;AccessToken=" + Secret + ";BaseUrl=https://misoca.example.test/api", "scheme and host")]
        [TestCase("Provider=Misoca;AccessToken=" + Secret + ";BaseUrl=not a url", "scheme and host")]
        [TestCase("Provider=Misoca;AccessToken=" + Secret + ";ExpectedUserId=abc", "ExpectedUserId")]
        public void 組み合わせの誤りは例外で秘密を出さない(string connectionString, string message)
        {
            var ex = Assert.Throws<MisocaException>(() => Read(connectionString).Validate())!;
            Assert.That(ex.Message, Does.Contain(message).And.Contain("'MI'"));
            Assert.That(ex.Message, Does.Not.Contain(Secret).And.Not.Contain("misoca.example.test"));
        }

        [TestCase("MaxRows=0")]
        [TestCase("MaxRows=abc")]
        [TestCase("MaxRows=-1")]
        [TestCase("TimeoutSeconds=1.5")]
        public void 数の誤りは既定値にせず例外(string part)
        {
            var ex = Assert.Throws<MisocaException>(() => Read("Provider=Misoca;AccessToken=a;" + part))!;
            Assert.That(ex.Message, Does.Contain("positive integer"));
        }

        [Test]
        public void httpはループバックだけ()
        {
            Assert.DoesNotThrow(Read("Provider=Misoca;AccessToken=a;BaseUrl=http://localhost:5094").Validate);
            Assert.DoesNotThrow(Read("Provider=Misoca;AccessToken=a;BaseUrl=http://127.0.0.1:5094/").Validate);
            Assert.Throws<MisocaException>(Read("Provider=Misoca;AccessToken=a;BaseUrl=http://192.0.2.1").Validate);
        }

        [Test]
        public void 接続はデータソースの中のMisocaだけを作り同じ設定は共有する()
        {
            var sources = new[]
            {
                Source("Provider=Misoca;AccessToken=shared-test-token", "A"),
                Source("Data Source=test.db", "SQL"),
                Source("Provider=Misoca;AccessToken=shared-test-token", "A"),
                Source("Provider=Misoca;AccessToken=other-test-token", "B"),
            };
            var connections = MisocaConnection.FromDataSources(sources);
            Assert.That(connections.Select(e => e.Settings.Name), Is.EqualTo(new[] { "A", "A", "B" }));
            Assert.That(connections[0], Is.SameAs(connections[1]));
            Assert.That(connections[0], Is.Not.SameAs(connections[2]));

            Assert.Throws<MisocaException>(() => MisocaConnection.FromDataSources(new[] { Source("Provider=Misoca", "C") }));
        }
    }
}
