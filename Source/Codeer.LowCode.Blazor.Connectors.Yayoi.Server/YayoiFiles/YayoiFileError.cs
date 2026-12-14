namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>弥生販売・弥生会計 Next のファイルの検査のエラーの種類 (ホストが利用者向けの文言を作るときの手がかり)。</summary>
    public enum YayoiFileErrorKind
    {
        /// <summary>文字コードとして読めないバイト (Shift-JIS (CP932) でない・途中で切れた 2 バイト文字・UTF-8 の BOM)。</summary>
        InvalidEncoding,
        /// <summary>ファイルに書けない文字 (CP932 に無い文字・制御文字・外字 (私用領域) の文字)。「?」には置き換えない。</summary>
        UnrepresentableCharacter,
        /// <summary>CSV の形が壊れている (閉じていない引用符・引用符の後ろの余計な文字)。</summary>
        InvalidCsv,
        /// <summary>列の数がレイアウトと違う。</summary>
        ColumnCountMismatch,
        /// <summary>必須の項目が空。</summary>
        RequiredMissing,
        /// <summary>数として読めない・数の形が違う (桁・小数・整数でない)。</summary>
        InvalidNumber,
        /// <summary>日付として読めない・範囲の外 (会計期間の外・伝票日付より前の納入期日など)。</summary>
        InvalidDate,
        /// <summary>レイアウトが知らない伝票区分。</summary>
        UnknownSlipType,
        /// <summary>レイアウトが知らない明細区分。</summary>
        UnknownLineType,
        /// <summary>行番号の飛び (伝票ごとに 1 から連番でない)。</summary>
        LineNumberGap,
        /// <summary>同じ伝票の行で、伝票の項目 (日付・得意先など) が食い違う。</summary>
        InconsistentSlip,
        /// <summary>伝票番号の重複 (受注は弥生販売が拒否する)。</summary>
        DuplicateSlipNumber,
        /// <summary>長さの上限を超えた (切り捨てない)。</summary>
        TooLong,
        /// <summary>値が決められた範囲・候補の外。</summary>
        InvalidValue,
        /// <summary>行が多すぎる (1 伝票・1 仕訳の明細の上限)。</summary>
        TooManyLines,
        /// <summary>明細が無い。</summary>
        NoLines,
        /// <summary>貸借が一致しない。</summary>
        Unbalanced,
        /// <summary>1 つの仕訳だけでファイルの上限を超える。</summary>
        TooLarge,
        /// <summary>台帳 (得意先・商品) のコードがファイルの中で重複している。</summary>
        DuplicateCode,
    }

    /// <summary>
    /// 弥生販売・弥生会計 Next のファイルの検査のエラー 1 つ。どの行・どの列・なぜ、が分かる。
    /// 文言 (<see cref="Message"/>) は英語。利用者向けの文言はホストが <see cref="Kind"/> と位置から作る。
    /// </summary>
    public sealed class YayoiFileError
    {
        /// <summary>種類。</summary>
        public YayoiFileErrorKind Kind { get; }

        /// <summary>理由 (英語)。値・ファイルの中身は入れない (位置と列の名前だけ)。</summary>
        public string Message { get; }

        /// <summary>
        /// ファイルの行 (1 から)。読むときは読んだファイルの物理的な行、書くときは書き出すファイルの行
        /// (弥生会計 Next で複数のファイルに分けるときは、そのファイルの中の行。<see cref="FileIndex"/> と組で見る)。ファイル全体のエラーでは null。
        /// </summary>
        public int? LineNumber { get; init; }

        /// <summary>列の番号 (1 から。弥生の項目一覧の No.・列の番号と同じ)。行全体のエラーでは null。</summary>
        public int? ColumnNumber { get; init; }

        /// <summary>列の名前 (弥生の項目一覧の項目名)。</summary>
        public string? ColumnName { get; init; }

        /// <summary>書くとき: 渡した伝票・仕訳の位置 (0 から)。</summary>
        public int? SourceIndex { get; init; }

        /// <summary>書くとき: その伝票・仕訳の中の明細の位置 (0 から)。</summary>
        public int? SourceLineIndex { get; init; }

        /// <summary>弥生会計 Next で複数のファイルに分けたとき: どのファイルか (0 から)。</summary>
        public int? FileIndex { get; init; }

        public YayoiFileError(YayoiFileErrorKind kind, string message)
        {
            Kind = kind;
            Message = message;
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (FileIndex != null) parts.Add($"file {FileIndex + 1}");
            if (SourceIndex != null) parts.Add($"source {SourceIndex}" + (SourceLineIndex != null ? $"/{SourceLineIndex}" : ""));
            if (LineNumber != null) parts.Add($"line {LineNumber}");
            if (ColumnNumber != null) parts.Add($"column {ColumnNumber}" + (ColumnName != null ? $" ({ColumnName})" : ""));
            return (parts.Count == 0 ? "" : string.Join(", ", parts) + ": ") + $"{Kind}: {Message}";
        }
    }
}
