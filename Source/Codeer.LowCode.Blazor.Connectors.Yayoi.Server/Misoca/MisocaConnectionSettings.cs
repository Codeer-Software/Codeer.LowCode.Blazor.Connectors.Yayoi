using Codeer.LowCode.Blazor.SystemSettings;
using System.Data.Common;
using System.Globalization;
using System.Net;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// Misoca (Misoca API v3) への接続の設定。データソース (DataSources) の ConnectionString に書く。認証は次のどちらか 1 つ。
    /// <list type="bullet">
    /// <item>"Provider=Misoca;AccessToken=..." — アクセストークンをそのまま使う (更新しない。期限が切れたら 401 の例外。試用向け)</item>
    /// <item>"Provider=Misoca;ClientId=...;ClientSecret=...;TokenFile=&lt;トークンのファイルの絶対パス&gt;" — トークンのファイルを読み、期限の前と 401 のときにリフレッシュトークンで更新してファイルに書き戻す。
    /// 最初のトークンのファイルは <see cref="MisocaAuthorization"/> (認可コードの交換) で作る</item>
    /// </list>
    /// ほかに BaseUrl (既定 https://app.misoca.jp)・ExpectedUserId・MaxRows・TimeoutSeconds。
    /// </summary>
    public class MisocaConnectionSettings
    {
        /// <summary>ConnectionString の Provider の値。これがあるデータソースを Misoca として扱う。</summary>
        public const string ProviderName = "Misoca";

        /// <summary>BaseUrl の既定。</summary>
        public const string DefaultBaseUrl = "https://app.misoca.jp";

        /// <summary>データソース名 (モジュールの DataSourceName)。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Misoca の URL (スキームとホストだけ)。API は {BaseUrl}/api/v3、トークンは {BaseUrl}/oauth2/token。https のみ (http はループバックのモックだけ)。</summary>
        public string BaseUrl { get; set; } = DefaultBaseUrl;

        /// <summary>アクセストークン (更新しない使い方)。<see cref="ClientId"/>・<see cref="ClientSecret"/>・<see cref="TokenFile"/> とはどちらか一方。</summary>
        public string AccessToken { get; set; } = string.Empty;

        /// <summary>Misoca に登録したアプリケーションの ID (トークンを更新する使い方)。</summary>
        public string ClientId { get; set; } = string.Empty;

        /// <summary>Misoca に登録したアプリケーションのシークレット (接続文字列ごと秘密として扱う)。</summary>
        public string ClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// トークンのファイルの絶対パス (JSON。access_token・refresh_token・期限)。コネクターが更新して書き戻すので、アプリのプロセスが書ける場所に置く。
        /// 中身は秘密 (デザインのプロジェクト・Git に入れない)。
        /// </summary>
        public string TokenFile { get; set; } = string.Empty;

        /// <summary>
        /// 認可したユーザーの ID (GET /user/me の id)。書けば最初の要求の前に 1 回確かめ、違えば何も送らずに例外にする (検証用と本番の取り違えを防ぐ)。空なら確かめない。
        /// </summary>
        public string ExpectedUserId { get; set; } = string.Empty;

        /// <summary>1 回の読み出しで Misoca から受け取る行の上限。超えたらエラーにする (黙って切り捨てない)。</summary>
        public int MaxRows { get; set; } = 5000;

        /// <summary>1 回の要求のタイムアウト (秒)。</summary>
        public int TimeoutSeconds { get; set; } = 100;

        /// <summary>トークンを更新する使い方か (<see cref="TokenFile"/> を書いたか)。</summary>
        public bool UsesTokenFile => !string.IsNullOrWhiteSpace(TokenFile);

        /// <summary>
        /// データソースが Misoca 用 (ConnectionString が Provider=Misoca) なら設定を読む。違えば null。
        /// 数の書き方が誤っていれば MisocaException (設定の誤りを黙って既定値にしない)。項目の組み合わせの検証は <see cref="Validate"/>。
        /// </summary>
        public static MisocaConnectionSettings? FromDataSource(DataSource dataSource)
        {
            DbConnectionStringBuilder builder;
            try
            {
                builder = new DbConnectionStringBuilder { ConnectionString = dataSource.ConnectionString };
            }
            catch (ArgumentException)
            {
                return null;
            }
            if (!builder.TryGetValue("Provider", out var provider) ||
                !string.Equals(provider?.ToString(), ProviderName, StringComparison.OrdinalIgnoreCase)) return null;

            string Get(string key) => builder.TryGetValue(key, out var v) ? v?.ToString()?.Trim() ?? string.Empty : string.Empty;
            int GetInt(string key, int defaultValue)
            {
                var text = Get(key);
                if (string.IsNullOrWhiteSpace(text)) return defaultValue;
                if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && 0 < v) return v;
                throw new MisocaException($"Misoca data source '{dataSource.Name}': {key} must be a positive integer.");
            }

            var defaults = new MisocaConnectionSettings();
            var baseUrl = Get(nameof(BaseUrl));
            return new MisocaConnectionSettings
            {
                Name = dataSource.Name,
                BaseUrl = string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl,
                AccessToken = Get(nameof(AccessToken)),
                ClientId = Get(nameof(ClientId)),
                ClientSecret = Get(nameof(ClientSecret)),
                TokenFile = Get(nameof(TokenFile)),
                ExpectedUserId = Get(nameof(ExpectedUserId)),
                MaxRows = GetInt(nameof(MaxRows), defaults.MaxRows),
                TimeoutSeconds = GetInt(nameof(TimeoutSeconds), defaults.TimeoutSeconds),
            };
        }

        //HttpClient のタイムアウトの上限 (int.MaxValue ミリ秒) に収まる秒数
        const int MaxTimeoutSeconds = int.MaxValue / 1000;

        string Owner => $"Misoca data source '{Name}'";

        /// <summary>書き方を確かめる。誤りは MisocaException (値そのもの・シークレット・パスは文言に入れない)。</summary>
        public void Validate()
        {
            GetBaseUri();
            var hasToken = !string.IsNullOrWhiteSpace(AccessToken);
            var hasClient = !string.IsNullOrWhiteSpace(ClientId) || !string.IsNullOrWhiteSpace(ClientSecret) || UsesTokenFile;
            if (hasToken == hasClient)
                throw new MisocaException($"{Owner}: write either AccessToken, or ClientId, ClientSecret and TokenFile (one of them).");
            if (hasClient)
            {
                if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(ClientSecret) || !UsesTokenFile)
                    throw new MisocaException($"{Owner}: ClientId, ClientSecret and TokenFile are required together.");
                if (!Path.IsPathFullyQualified(TokenFile))
                    throw new MisocaException($"{Owner}: TokenFile must be an absolute path.");
            }
            if (!string.IsNullOrEmpty(ExpectedUserId) && !ExpectedUserId.All(char.IsAsciiDigit))
                throw new MisocaException($"{Owner}: ExpectedUserId must be the id (digits) of the Misoca user (the id of GET /user/me).");
            if (MaxRows <= 0 || TimeoutSeconds <= 0) throw new MisocaException($"{Owner}: {nameof(MaxRows)} and {nameof(TimeoutSeconds)} must be positive.");
            if (MaxTimeoutSeconds < TimeoutSeconds) throw new MisocaException($"{Owner}: {nameof(TimeoutSeconds)} must be {MaxTimeoutSeconds} or less.");
        }

        /// <summary>BaseUrl を確かめて、末尾の / の無い形で返す。https のみ (http はループバックだけ)。パス・クエリは書けない。</summary>
        internal string GetBaseUri()
        {
            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) ||
                (uri.AbsolutePath != "/" && uri.AbsolutePath.Length != 0) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new MisocaException($"{Owner}: BaseUrl must be the scheme and host of Misoca (for example {DefaultBaseUrl}).");
            if (uri.Scheme == Uri.UriSchemeHttps) return uri.GetLeftPart(UriPartial.Authority);
            if (uri.Scheme == Uri.UriSchemeHttp && IsLoopback(uri)) return uri.GetLeftPart(UriPartial.Authority);
            throw new MisocaException($"{Owner}: BaseUrl must be https (http is allowed only for a loopback address, such as a local mock).");
        }

        static bool IsLoopback(Uri uri)
            => uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip));

        //同じ接続先・同じ資格情報なら同じ接続 (トークン・利用者の確かめ) を使う。シークレットは変えたら別の接続になるように含める
        internal string GetIdentityKey()
            => string.Join("\n", Name, BaseUrl, AccessToken, ClientId, ClientSecret, UsesTokenFile ? Path.GetFullPath(TokenFile) : string.Empty,
                ExpectedUserId, MaxRows, TimeoutSeconds);
    }
}
