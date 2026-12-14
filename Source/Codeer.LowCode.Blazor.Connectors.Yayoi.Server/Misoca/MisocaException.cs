using System.Net;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>Misoca との連携の失敗の種類。</summary>
    public enum MisocaErrorKind
    {
        /// <summary>設定の誤り・このコネクターが扱えない操作。</summary>
        NotSupported,
        /// <summary>認証に失敗した (アクセストークンが無効・期限切れ、リフレッシュトークンが受け付けられない、401)。再認可が要ることがある。</summary>
        Authentication,
        /// <summary>認可したユーザーが接続文字列の ExpectedUserId と違う (検証用と本番の取り違え)。何も送っていない。</summary>
        UserMismatch,
        /// <summary>権限が無い (403。read のスコープで書き込もうとしたなど)。</summary>
        Forbidden,
        /// <summary>対象が無い (404)。</summary>
        NotFound,
        /// <summary>要求の誤り・Misoca の検証のエラー (400・422 など)。</summary>
        InvalidRequest,
        /// <summary>ほかの更新と衝突した (409)。</summary>
        Conflict,
        /// <summary>Misoca 側・通信の障害 (429・5xx・つながらない)。書き込みでは、送っていないことが分かっているときだけこれになる。</summary>
        ServiceUnavailable,
        /// <summary>書き込みを送ったあと結果を受け取れなかった。Misoca 側で処理されたかどうかは分からない。</summary>
        WriteResultUnknown,
        /// <summary>上のどれにも当たらない応答 (読めない応答・リダイレクトなど)。</summary>
        Unknown,
    }

    /// <summary>Misoca との連携の失敗。メッセージにクライアントシークレット・トークン・ホスト名は入らない。</summary>
    public class MisocaException : Exception
    {
        public MisocaErrorKind Kind { get; }

        /// <summary>HTTP ステータス (応答を受け取っていれば)。</summary>
        public HttpStatusCode? StatusCode { get; }

        public MisocaException(string message, MisocaErrorKind kind = MisocaErrorKind.NotSupported, Exception? innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
        }

        public MisocaException(string message, MisocaErrorKind kind, HttpStatusCode? statusCode, Exception? innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
            StatusCode = statusCode;
        }
    }
}
