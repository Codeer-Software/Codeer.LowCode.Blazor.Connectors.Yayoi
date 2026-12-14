using System.Diagnostics.CodeAnalysis;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// 弥生販売に取り込ませる受注伝票 1 枚 (新規の受注だけ)。区分の値は弥生販売の項目一覧の値 (このライブラリは候補を検査しない。明細区分だけはレイアウトの候補で検査する)。
    /// 削除マーク (1)・伝票区分 (21)・行番号 (1 から) はライブラリが入れる。
    /// </summary>
    public sealed class YayoiHanbaiOrder
    {
        /// <summary>受注番号 (伝票番号。半角数字 8 桁まで)。弥生販売で使っていない番号にする (重複は弥生販売が拒否する。ファイルの中の重複はエラー)。</summary>
        public required string SlipNumber { get; init; }
        /// <summary>伝票日付 (西暦 8 桁で書く)。</summary>
        public required DateOnly SlipDate { get; init; }
        /// <summary>得意先コード (得意先台帳のコード)。</summary>
        public required string CustomerCode { get; init; }
        /// <summary>取引区分 (1: 掛売・2: 現金・3: サンプル・4: 都度請求)。</summary>
        public required int TradeType { get; init; }
        /// <summary>税転嫁 (1: 外税/伝票計・2: 外税/請求時・3: 内税・4: 輸出・5: 内税/総額・6: 内税/請求時・7: 外税/請求時調整・9: 外税/手入力)。</summary>
        public required int TaxTransfer { get; init; }
        /// <summary>金額端数処理 (1: 切り捨て・2: 切り上げ・3: 四捨五入)。</summary>
        public required int AmountRounding { get; init; }
        /// <summary>税端数処理 (1: 切り捨て・2: 切り上げ・3: 四捨五入)。</summary>
        public required int TaxRounding { get; init; }
        /// <summary>納入期日 (伝票日付より前は不可)。</summary>
        public required DateOnly DeliveryDueDate { get; init; }
        /// <summary>納入先コード。</summary>
        public string? DeliveryCode { get; init; }
        /// <summary>担当者コード。</summary>
        public string? StaffCode { get; init; }
        /// <summary>得意先名称。</summary>
        public string? CustomerName { get; init; }
        /// <summary>
        /// 上のプロパティに無い列の値 (キー = <see cref="YayoiHanbaiColumn.Key"/> → 書く文字)。伝票のすべての明細の行に入る。
        /// 上のプロパティが書く列・空白の列・エクスポートのみの列は指定できない。
        /// </summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
        /// <summary>明細 (1–100 行)。この順に行番号を 1 から振る。</summary>
        public required IReadOnlyList<YayoiHanbaiOrderLine> Lines { get; init; }
    }

    /// <summary>受注伝票の明細 1 行。</summary>
    public sealed class YayoiHanbaiOrderLine
    {
        /// <summary>明細区分 (0: 伝票摘要・1: 通常・3: 値引・4: 諸経費・5: 摘要・6: メモ・9: 手入力消費税・99: 伝票消費税)。</summary>
        public required int LineType { get; init; }
        /// <summary>商品コード (商品台帳のコード。項目一覧では必須)。</summary>
        public required string ProductCode { get; init; }
        /// <summary>商品名。</summary>
        public string? ProductName { get; init; }
        /// <summary>課税区分 (10: 課税 3.0%・11: 課税 5.0%・12: 課税 8.0%・13: 課税 10.0%・…・30: 課税(軽) 8.0%・70: 免税(輸)・80: 非課税・90: 対象外)。</summary>
        public required int TaxCategory { get; init; }
        /// <summary>単位。</summary>
        public string? Unit { get; init; }
        /// <summary>数量 (受注数。整数部と小数部の合計 7 桁・小数 4 桁まで)。</summary>
        public decimal? Quantity { get; init; }
        /// <summary>単価 (整数部と小数部の合計 8 桁・小数 4 桁まで)。</summary>
        public decimal? UnitPrice { get; init; }
        /// <summary>金額 (整数 9 桁まで)。</summary>
        public decimal? Amount { get; init; }
        /// <summary>倉庫コード。</summary>
        public string? WarehouseCode { get; init; }
        /// <summary>備考。</summary>
        public string? Remarks { get; init; }
        /// <summary>上のプロパティに無い列の値 (キー → 書く文字)。伝票の <see cref="YayoiHanbaiOrder.Values"/> と同じ規則。同じ列があればこちらが優先。</summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
    }

    /// <summary>弥生販売の取り込みファイル (受注・売上・得意先台帳・商品台帳) を作った結果。エラーが 1 つでもあればファイルは作らない (<see cref="Content"/> は null)。</summary>
    public sealed class YayoiHanbaiWriteResult
    {
        /// <summary>ファイルのバイト列 (Shift-JIS (CP932)・カンマ区切り・改行は CR LF・見出しの行なし)。エラーがあれば null。</summary>
        public byte[]? Content { get; }
        /// <summary><see cref="Content"/> の SHA-256 (小文字の 16 進)。エラーがあれば null。</summary>
        public string? ContentHash { get; }
        /// <summary>エラーの一覧。空なら合格。</summary>
        public IReadOnlyList<YayoiFileError> Errors { get; }
        /// <summary>伝票の数 (台帳では 0)。</summary>
        public int SlipCount { get; }
        /// <summary>ファイルの行の数 (伝票では明細の行の数・台帳では件数)。</summary>
        public int LineCount { get; }
        /// <summary>明細の金額の合計 (空は 0。台帳では 0)。</summary>
        public decimal TotalAmount { get; }

        /// <summary>合格したか (エラーが無い)。</summary>
        [MemberNotNullWhen(true, nameof(Content), nameof(ContentHash))]
        public bool IsAccepted => Content != null;

        internal YayoiHanbaiWriteResult(byte[]? content, IReadOnlyList<YayoiFileError> errors, int slipCount, int lineCount, decimal totalAmount)
        {
            Errors = errors;
            Content = errors.Count == 0 ? content : null;
            ContentHash = Content == null ? null : YayoiFiles.FileText.Hash(Content);
            SlipCount = slipCount;
            LineCount = lineCount;
            TotalAmount = totalAmount;
        }
    }
}
