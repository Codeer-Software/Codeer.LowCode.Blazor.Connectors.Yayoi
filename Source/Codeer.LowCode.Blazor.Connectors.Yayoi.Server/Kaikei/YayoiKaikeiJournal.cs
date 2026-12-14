namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// 弥生会計 Next に取り込ませる仕訳 1 つ。明細が 1 行なら「1 行の仕訳」(識別フラグ 2000)、2 行以上なら「複数行の仕訳」(2110 / 2100 / 2101) で書く。
    /// 勘定科目・税区分などの名前は事業所ごとに違うので、このライブラリは名前の中身を検査しない (対応付けはホストの仕事)。
    /// </summary>
    public sealed class YayoiKaikeiJournal
    {
        /// <summary>取引日付 (会計期間の中。<see cref="YayoiKaikeiWriteOptions.PeriodStart"/> / <see cref="YayoiKaikeiWriteOptions.PeriodEnd"/> を渡せば検査する)。</summary>
        public required DateOnly Date { get; init; }

        /// <summary>本決算の仕訳 (決算の列に「本決」を書く)。既定は通常の仕訳 (空)。</summary>
        public bool IsClosingEntry { get; init; }

        /// <summary>明細 (1–100 行)。1 行なら借方と貸方の両方が要る。2 行以上なら行ごとに借方・貸方のどちらか (または両方)。</summary>
        public required IReadOnlyList<YayoiKaikeiJournalLine> Lines { get; init; }
    }

    /// <summary>仕訳の明細 1 行 (借方・貸方・摘要)。</summary>
    public sealed class YayoiKaikeiJournalLine
    {
        /// <summary>借方。無い行 (複数行の仕訳で貸方だけの行) は null (勘定科目を空、税込金額を 0 で書く)。</summary>
        public YayoiKaikeiEntry? Debit { get; init; }

        /// <summary>貸方。無い行は null。</summary>
        public YayoiKaikeiEntry? Credit { get; init; }

        /// <summary>摘要 (256 文字まで。弥生会計 Next は超えた分を切り捨てるが、このライブラリはエラーにする)。</summary>
        public string? Description { get; init; }

        /// <summary>仕訳メモ (200 文字まで。超えればエラー)。</summary>
        public string? Memo { get; init; }

        /// <summary>付箋1 (0 (指定なし)–5)。null なら空。</summary>
        public int? Sticky { get; init; }
    }

    /// <summary>借方または貸方の 1 つ。金額は整数の円。</summary>
    public sealed class YayoiKaikeiEntry
    {
        /// <summary>勘定科目 (24 文字まで)。</summary>
        public required string Account { get; init; }

        /// <summary>補助科目 (24 文字まで。取引先を設定する科目 (売掛金など) では 22 文字以上を弥生会計 Next が切り捨てるので、21 文字まで)。</summary>
        public string? SubAccount { get; init; }

        /// <summary>部門 (24 文字まで)。</summary>
        public string? Department { get; init; }

        /// <summary>税区分 (事業所の設定にある名前。弥生会計 Next の「税区分の記述形式」に従う)。</summary>
        public required string TaxCategory { get; init; }

        /// <summary>税込金額 (整数の円。プラスは 12 桁まで、マイナスは 11 桁まで)。</summary>
        public required long Amount { get; init; }

        /// <summary>消費税額 (整数の円)。経理方式が税抜 (<see cref="YayoiKaikeiTaxMethod.Exclusive"/>) なら必須。弥生会計 Next は税込金額から計算しない。</summary>
        public long? TaxAmount { get; init; }

        /// <summary>取引先名 (300 文字まで)。どれかの行に指定があれば、ファイルを 27 項目で書く (無ければ 25 項目)。</summary>
        public string? PartnerName { get; init; }
    }

    /// <summary>経理方式 (消費税額の列を必須にするか)。</summary>
    public enum YayoiKaikeiTaxMethod
    {
        /// <summary>税込。消費税額は空でよい。</summary>
        Inclusive,
        /// <summary>税抜。借方・貸方の消費税額が必須。</summary>
        Exclusive,
    }

    /// <summary>
    /// 仕訳のファイルの文字コード。弥生会計 Next の公式のページ (インポートデータの記述形式) には文字コードの指定が無いので、
    /// 既定は弥生の製品で一般的な Shift-JIS にした (実物で未確認)。
    /// </summary>
    public enum YayoiKaikeiEncoding
    {
        /// <summary>Shift-JIS (CP932)。既定。</summary>
        ShiftJis,
        /// <summary>UTF-8 (BOM なし)。</summary>
        Utf8,
        /// <summary>UTF-8 (BOM あり)。</summary>
        Utf8WithBom,
    }

    /// <summary>仕訳のファイルを書くときの設定。</summary>
    public sealed class YayoiKaikeiWriteOptions
    {
        /// <summary>弥生会計 Next の 1 ファイルの明細の行の上限。</summary>
        public const int OfficialMaxLinesPerFile = 5000;

        /// <summary>弥生会計 Next の 1 ファイルの大きさの上限 (500 MB。1 MB = 1,000,000 バイトとして小さい方に取った)。</summary>
        public const long OfficialMaxBytesPerFile = 500_000_000;

        /// <summary>経理方式。既定は税込。</summary>
        public YayoiKaikeiTaxMethod TaxMethod { get; init; } = YayoiKaikeiTaxMethod.Inclusive;

        /// <summary>文字コード。既定は Shift-JIS (未確認)。</summary>
        public YayoiKaikeiEncoding Encoding { get; init; } = YayoiKaikeiEncoding.ShiftJis;

        /// <summary>会計期間の初日。<see cref="PeriodEnd"/> と組で渡すと、期間の外の取引日付をエラーにする (弥生会計 Next は会計期間の外を取り込まない)。</summary>
        public DateOnly? PeriodStart { get; init; }

        /// <summary>会計期間の末日。</summary>
        public DateOnly? PeriodEnd { get; init; }

        /// <summary>1 ファイルの明細の行の上限 (1–5,000。既定 5,000)。超えるときは仕訳の境目で次のファイルに分ける。</summary>
        public int MaxLinesPerFile { get; init; } = OfficialMaxLinesPerFile;

        /// <summary>1 ファイルのバイト数の上限 (1–500,000,000。既定 500,000,000)。超えるときは仕訳の境目で次のファイルに分ける。</summary>
        public long MaxBytesPerFile { get; init; } = OfficialMaxBytesPerFile;
    }
}
