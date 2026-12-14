namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Kaikei
{
    /// <summary>仕訳データのインポートの列 1 つ (弥生会計 Next の公式のページ「インポートデータの記述形式」の表の 1 行)。</summary>
    sealed record KaikeiColumn(int Number, string Name, bool Required, int? MaxChars, bool Imported);

    /// <summary>
    /// 弥生会計 Next の仕訳データのインポートの列 (公式のページの「仕訳データのインポート項目一覧」の順・27 列)。
    /// 1–25 列は常に書き、26・27 列 (取引先名) は指定があるときだけ書く (ページ: 「25項目または27項目である必要があります」)。
    /// MaxChars は文字数 (半角・全角を問わない)。「取り込まない」列は空で書く。
    /// </summary>
    static class KaikeiColumns
    {
        public const int Flag = 1;
        public const int SlipNo = 2;
        public const int Closing = 3;
        public const int Date = 4;
        public const int DebitAccount = 5;
        public const int DebitSubAccount = 6;
        public const int DebitDepartment = 7;
        public const int DebitTaxCategory = 8;
        public const int DebitAmount = 9;
        public const int DebitTaxAmount = 10;
        public const int CreditAccount = 11;
        public const int CreditSubAccount = 12;
        public const int CreditDepartment = 13;
        public const int CreditTaxCategory = 14;
        public const int CreditAmount = 15;
        public const int CreditTaxAmount = 16;
        public const int Description = 17;
        public const int Number = 18;
        public const int DueDate = 19;
        public const int Type = 20;
        public const int Source = 21;
        public const int Memo = 22;
        public const int Sticky1 = 23;
        public const int Sticky2 = 24;
        public const int Adjustment = 25;
        public const int DebitPartnerName = 26;
        public const int CreditPartnerName = 27;

        /// <summary>取引先名の列が無いときの列の数。</summary>
        public const int ShortCount = 25;

        public static readonly IReadOnlyList<KaikeiColumn> All =
        [
            new(1, "識別フラグ", true, 4, true),
            new(2, "伝票No", false, null, false),
            new(3, "決算", false, 2, true),
            new(4, "取引日付", true, null, true),
            new(5, "借方勘定科目", true, 24, true),
            new(6, "借方補助科目", false, 24, true),
            new(7, "借方部門", false, 24, true),
            new(8, "借方税区分", true, null, true),
            new(9, "借方税込金額", true, 12, true),
            new(10, "借方消費税額", false, 12, true),
            new(11, "貸方勘定科目", true, 24, true),
            new(12, "貸方補助科目", false, 24, true),
            new(13, "貸方部門", false, 24, true),
            new(14, "貸方税区分", true, null, true),
            new(15, "貸方税込金額", true, 12, true),
            new(16, "貸方消費税額", false, 12, true),
            new(17, "摘要", false, 256, true),
            new(18, "番号", false, null, false),
            new(19, "期日", false, null, false),
            new(20, "タイプ", false, null, false),
            new(21, "生成元", false, null, false),
            new(22, "仕訳メモ", false, 200, true),
            new(23, "付箋1", false, 1, true),
            new(24, "付箋2", false, null, false),
            new(25, "調整", false, null, false),
            new(26, "借方取引先名", false, 300, true),
            new(27, "貸方取引先名", false, 300, true),
        ];

        public static KaikeiColumn Get(int number) => All[number - 1];

        /// <summary>
        /// 補助科目に取引先を設定する必要がある勘定科目 (公式のページの列挙)。この科目の補助科目は 22 文字以上を弥生会計 Next が切り捨てる。
        /// 事業所で科目の名前を変えていれば当たらない。
        /// </summary>
        public static readonly IReadOnlySet<string> PartnerSubAccountAccounts = new HashSet<string>(StringComparer.Ordinal)
        {
            "売掛金", "買掛金", "受取手形", "支払手形", "未収入金", "未払金", "未払費用", "短期借入金", "長期借入金",
        };

        /// <summary>取引先を設定する科目の補助科目の文字数の上限 (22 文字以上は切り捨てられる)。</summary>
        public const int PartnerSubAccountMaxChars = 21;

        /// <summary>税込金額・消費税額の範囲 (プラスは 12 桁まで、マイナスは 11 桁まで)。</summary>
        public const long MaxAmount = 999_999_999_999;
        public const long MinAmount = -99_999_999_999;
    }
}
