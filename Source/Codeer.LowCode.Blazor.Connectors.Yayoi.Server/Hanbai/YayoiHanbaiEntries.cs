namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// 弥生販売に取り込ませる得意先 1 件 (得意先台帳の 1 行)。
    /// 取り込みで必須の区分 (取引区分・単価種類・税転嫁・回収サイクル・手数料負担区分・金額端数処理・税端数処理・参照表示・出力方法) は <see cref="Values"/> に項目名で入れる
    /// (値は弥生販売の項目一覧の値。このライブラリは候補を検査しない。空なら必須の欠けとしてエラー)。
    /// 弥生販売に同じコードの得意先が既にあるときの扱い (上書き・拒否) は未確認。
    /// </summary>
    public sealed class YayoiHanbaiCustomerEntry
    {
        /// <summary>得意先コード (14 バイトまで)。ファイルの中の重複はエラー。</summary>
        public required string Code { get; init; }
        /// <summary>得意先名称。</summary>
        public string? Name { get; init; }
        /// <summary>得意先フリガナ。</summary>
        public string? Kana { get; init; }
        /// <summary>得意先略称。</summary>
        public string? ShortName { get; init; }
        /// <summary>郵便番号。</summary>
        public string? PostalCode { get; init; }
        /// <summary>住所1。</summary>
        public string? Address1 { get; init; }
        /// <summary>住所2。</summary>
        public string? Address2 { get; init; }
        /// <summary>TEL。</summary>
        public string? Tel { get; init; }
        /// <summary>FAX。</summary>
        public string? Fax { get; init; }
        /// <summary>請求先コード (得意先台帳のコード)。</summary>
        public string? BillingCustomerCode { get; init; }
        /// <summary>
        /// 上のプロパティに無い列の値 (キー = <see cref="YayoiHanbaiColumn.Key"/> → 書く文字)。上のプロパティが書く列・空白の列は指定できない。
        /// </summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
    }

    /// <summary>
    /// 弥生販売に取り込ませる商品 1 件 (商品台帳の 1 行)。
    /// 取り込みで必須の区分 (在庫管理・在庫評価方法・参照表示) は <see cref="Values"/> に項目名で入れる (空なら必須の欠けとしてエラー)。
    /// 弥生販売に同じコードの商品が既にあるときの扱い (上書き・拒否) は未確認。
    /// </summary>
    public sealed class YayoiHanbaiProductEntry
    {
        /// <summary>商品コード (14 バイトまで)。ファイルの中の重複はエラー。</summary>
        public required string Code { get; init; }
        /// <summary>商品名称。</summary>
        public string? Name { get; init; }
        /// <summary>商品フリガナ。</summary>
        public string? Kana { get; init; }
        /// <summary>規格・型番。</summary>
        public string? ModelNumber { get; init; }
        /// <summary>単位。</summary>
        public string? Unit { get; init; }
        /// <summary>課税区分 (商品台帳の値。1: 課税・2: 課税(自)・3: 課税(軽)・8: 非課税・9: 対象外。必須)。</summary>
        public int? TaxCategory { get; init; }
        /// <summary>上のプロパティに無い列の値 (<see cref="YayoiHanbaiCustomerEntry.Values"/> と同じ規則)。</summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
    }

    /// <summary>
    /// 弥生販売に取り込ませる売上伝票 1 枚。区分の値は弥生販売の項目一覧の値 (このライブラリは候補を検査しない。明細区分だけはレイアウトの候補で検査する)。
    /// 削除マーク (1)・伝票区分 (24)・行番号 (1 から) はライブラリが入れる。
    /// <para>
    /// <b>同じ伝票番号を弥生販売は受け付ける</b> (受注と違い、売上は同じ番号の伝票を登録できる。弥生のサポートの説明)。
    /// 同じファイルを二度取り込むと、売上が二重に登録される。取り込んだかどうかの記録と二度目を止めるのはホストの仕事。
    /// </para>
    /// </summary>
    public sealed class YayoiHanbaiSale
    {
        /// <summary>売上番号 (伝票番号。半角数字 8 桁まで)。空なら弥生販売が "00000000" として取り込む (項目一覧)。ファイルの中の重複もエラーにしない。</summary>
        public string? SlipNumber { get; init; }
        /// <summary>伝票日付 (西暦 8 桁で書く)。</summary>
        public required DateOnly SlipDate { get; init; }
        /// <summary>締めフラグ (1: 今回・2: 次回)。</summary>
        public required int ClosingFlag { get; init; }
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
        /// <summary>回収予定日。取引区分が 4 (都度請求) のときだけ (ほかの取引区分では弥生販売が取り込まないので、指定はエラー)。</summary>
        public DateOnly? CollectionDueDate { get; init; }
        /// <summary>納入期日。</summary>
        public DateOnly? DeliveryDueDate { get; init; }
        /// <summary>納入先コード。</summary>
        public string? DeliveryCode { get; init; }
        /// <summary>担当者コード。</summary>
        public string? StaffCode { get; init; }
        /// <summary>得意先名称。</summary>
        public string? CustomerName { get; init; }
        /// <summary>
        /// 上のプロパティに無い列の値 (キー = <see cref="YayoiHanbaiColumn.Key"/> → 書く文字)。伝票のすべての明細の行に入る。
        /// 上のプロパティが書く列・空白の列・エクスポートのみの列・取り込みでは空にする列 (入金区分コード) は指定できない。
        /// 数量・単価に小数があるときは「数量小数桁」「単価小数桁」(0–4。空は 0) をその桁以上にする (少ないとエラー)。
        /// </summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
        /// <summary>明細 (1–100 行)。この順に行番号を 1 から振る。</summary>
        public required IReadOnlyList<YayoiHanbaiSaleLine> Lines { get; init; }
    }

    /// <summary>売上伝票の明細 1 行。</summary>
    public sealed class YayoiHanbaiSaleLine
    {
        /// <summary>明細区分 (0: 伝票摘要・1: 通常・2: 返品・3: 値引・4: 諸経費・5: 摘要・6: メモ・9: 請求時消費税/手入力消費税・99: 伝票消費税)。</summary>
        public required int LineType { get; init; }
        /// <summary>商品コード (商品台帳のコード。項目一覧では必須)。</summary>
        public required string ProductCode { get; init; }
        /// <summary>商品名 (項目一覧の「商品名/入金内容」)。</summary>
        public string? ProductName { get; init; }
        /// <summary>課税区分 (10: 課税 3.0%・11: 課税 5.0%・12: 課税 8.0%・13: 課税 10.0%・…・30: 課税(軽) 8.0%・70: 免税(輸)・80: 非課税・90: 対象外)。</summary>
        public required int TaxCategory { get; init; }
        /// <summary>単位。</summary>
        public string? Unit { get; init; }
        /// <summary>数量 (整数部と小数部の合計 7 桁・小数は「数量小数桁」まで)。</summary>
        public decimal? Quantity { get; init; }
        /// <summary>単価 (整数部と小数部の合計 8 桁・小数は「単価小数桁」まで)。</summary>
        public decimal? UnitPrice { get; init; }
        /// <summary>金額 (整数 9 桁まで)。</summary>
        public decimal? Amount { get; init; }
        /// <summary>倉庫コード (空なら弥生販売が "0000" として取り込む)。</summary>
        public string? WarehouseCode { get; init; }
        /// <summary>備考。</summary>
        public string? Remarks { get; init; }
        /// <summary>上のプロパティに無い列の値 (キー → 書く文字)。伝票の <see cref="YayoiHanbaiSale.Values"/> と同じ規則。同じ列があればこちらが優先。</summary>
        public IReadOnlyDictionary<string, string>? Values { get; init; }
    }
}
