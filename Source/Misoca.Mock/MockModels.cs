namespace Misoca.Mock
{
    /// <summary>
    /// 資料 (公開の Swagger) から決まらない挙動の切り替え。テストは切り替えの両側でコネクターが同じ結果になることを確かめる (どちらかに合わせたコードを書かない)。
    /// </summary>
    public sealed class MockMisocaBehavior
    {
        /// <summary>リフレッシュトークンでの更新で、新しいリフレッシュトークンを返して前のものを使えなくする (true)。false なら応答にリフレッシュトークンを入れず、前のものを使い続けられる。</summary>
        public bool RotateRefreshToken { get; set; } = true;

        /// <summary>発行するアクセストークンの有効期間 (秒。応答の expires_in)。0 なら expires_in を返さない (期限の無いトークン)。</summary>
        public int AccessTokenLifetimeSeconds { get; set; } = 86400;

        /// <summary>1 ページの件数の上限 (per_page をこれに切り詰める)。Swagger では 100。</summary>
        public int MaxPerPage { get; set; } = 100;

        /// <summary>per_page を指定しないときの件数 (v3 の共通仕様では 25)。</summary>
        public int DefaultPerPage { get; set; } = 25;

        /// <summary>取引先・送り先の一覧をページに分ける (Swagger には page / per_page が無い。分けるかは資料から決まらない)。</summary>
        public bool PaginateContacts { get; set; }

        /// <summary>ID での 1 件の読み出しで、ごみ箱・非表示の行も返す (true) か、404 にする (false)。資料から決まらない。</summary>
        public bool GetByIdReturnsHidden { get; set; } = true;

        /// <summary>書類の一覧の要素に明細 (items) を入れる (true) か、入れない (false。1 件の読み出しにだけ入る)。資料から決まらない。</summary>
        public bool ListIncludesItems { get; set; } = true;

        /// <summary>
        /// 一覧の Link ヘッダーの URL (rel="next"・"last") に、要求のクエリ (type・per_page など) を引き継ぐ (true) か、page だけにする (false)。資料からはどちらとも読める。
        /// </summary>
        public bool NextLinkKeepsQuery { get; set; } = true;
    }

    /// <summary>次の要求 (Method・PathPrefix に合うもの) に起こす障害。1 回で消える。</summary>
    public sealed class MockFault
    {
        /// <summary>合わせるメソッド (GET・POST・PUT・DELETE)。null ならどれでも。</summary>
        public string? Method { get; set; }

        /// <summary>合わせるパスの先頭 (/api/v3/invoices・/oauth2/token など)。null ならどれでも。</summary>
        public string? PathPrefix { get; set; }

        /// <summary>返すステータス (Abort・AbortAfterProcessing でないとき)。</summary>
        public int Status { get; set; } = 500;

        /// <summary>Retry-After (秒)。</summary>
        public int? RetryAfterSeconds { get; set; }

        /// <summary>何もせずに接続を切る (応答を返さない)。</summary>
        public bool Abort { get; set; }

        /// <summary>要求を処理した (書き込んだ) あとで、応答を返さずに接続を切る。</summary>
        public bool AbortAfterProcessing { get; set; }

        /// <summary>Status で返す本文 (null なら reasons の JSON)。</summary>
        public string? Body { get; set; }
    }

    /// <summary>受けた要求の記録。</summary>
    public sealed record MockRecordedRequest(string Method, string Path, string QueryString, string? Body, string? Authorization)
    {
        /// <summary>クエリの値 (無ければ null)。</summary>
        public string? Query(string name)
        {
            foreach (var part in QueryString.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                if (Uri.UnescapeDataString(pair[0]) == name) return pair.Length == 2 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty;
            }
            return null;
        }
    }

    /// <summary>モックへの要求 (HTTP から切り離したもの)。</summary>
    public sealed class MockRequest
    {
        public string Method { get; init; } = "GET";
        public string Path { get; init; } = string.Empty;
        public string QueryString { get; init; } = string.Empty;
        public string? Body { get; init; }
        public string? ContentType { get; init; }
        public string? Authorization { get; init; }
        /// <summary>要求の宛先の根 (http://localhost:5094 など。Link ヘッダーの URL に使う)。</summary>
        public string Origin { get; init; } = string.Empty;
    }

    /// <summary>モックの応答。</summary>
    public sealed class MockResponse
    {
        public int Status { get; set; } = 200;
        public string ContentType { get; set; } = "application/json";
        public string? Body { get; set; }
        public byte[]? BinaryBody { get; set; }
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>応答を返さずに接続を切る。</summary>
        public bool Abort { get; set; }
    }
}
