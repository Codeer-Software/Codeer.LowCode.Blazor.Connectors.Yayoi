using System.Diagnostics.CodeAnalysis;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// ファイルを読んだ結果。エラーが 1 つでもあれば <see cref="Content"/> は null (一部の行だけを通さない)。
    /// 行に触るには <see cref="IsAccepted"/> (または <see cref="Content"/> の null) を確かめる必要がある。
    /// </summary>
    /// <typeparam name="TContent">合格したときの中身 (行の一覧・件数・合計)。</typeparam>
    public sealed class YayoiReadResult<TContent> where TContent : class
    {
        /// <summary>合格したときの中身。エラーがあれば null。</summary>
        public TContent? Content { get; }

        /// <summary>エラーの一覧 (ファイルの行の順)。空なら合格。</summary>
        public IReadOnlyList<YayoiFileError> Errors { get; }

        /// <summary>
        /// ファイルのバイト列の SHA-256 (小文字の 16 進 64 文字)。同じファイルの二度の取り込みをホストが見分けるため。
        /// 合格していなくても計算する。
        /// </summary>
        public string ContentHash { get; }

        /// <summary>データの行の数 (見出しの行と空の行を除く。エラーの行も数える。プレビューの件数用)。</summary>
        public int RecordCount { get; }

        /// <summary>合格したか (エラーが無い)。true なら <see cref="Content"/> は null でない。</summary>
        [MemberNotNullWhen(true, nameof(Content))]
        public bool IsAccepted => Content != null;

        internal YayoiReadResult(TContent? content, IReadOnlyList<YayoiFileError> errors, string contentHash, int recordCount)
        {
            Content = errors.Count == 0 ? content : null;
            Errors = errors;
            ContentHash = contentHash;
            RecordCount = recordCount;
        }
    }
}
