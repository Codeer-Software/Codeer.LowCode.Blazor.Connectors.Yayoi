using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>弥生販売のファイルの種類 (1 行が何を表すか)。</summary>
    public enum YayoiHanbaiRecordKind
    {
        /// <summary>得意先台帳 (1 行 = 得意先 1 件)。</summary>
        Customer,
        /// <summary>商品台帳 (1 行 = 商品 1 件)。</summary>
        Product,
        /// <summary>受注伝票・受注明細表 (1 行 = 受注の明細 1 行)。</summary>
        OrderLine,
        /// <summary>売上伝票・売上明細表 (1 行 = 売上の明細 1 行)。</summary>
        SalesLine,
    }

    /// <summary>列の値の種類 (弥生の項目一覧の「型」)。</summary>
    public enum YayoiHanbaiValueType
    {
        /// <summary>文字。コードも文字のまま扱う (先頭のゼロを残す)。</summary>
        Text,
        /// <summary>数字 (半角。符号と小数点を含んでよい)。.NET では decimal (区分・行番号は int)。</summary>
        Number,
        /// <summary>日付 (和暦 6 桁 eemmdd または西暦 8 桁 yyyymmdd。書くときは西暦 8 桁)。</summary>
        Date,
        /// <summary>空白・予備の列 (読むときは中身を見ない・書くときは空)。</summary>
        Blank,
    }

    /// <summary>弥生販売のファイルの列 1 つの定義 (弥生の項目一覧の 1 行)。</summary>
    public sealed class YayoiHanbaiColumn
    {
        /// <summary>列の番号 (1 から。項目一覧の No.)。</summary>
        public int Number { get; }

        /// <summary>項目名 (項目一覧のとおり)。</summary>
        public string Name { get; }

        /// <summary>
        /// 行の値を引く名前 (<see cref="YayoiHanbaiCustomer.Values"/> などのキー)。既定は項目名。
        /// 同じ項目名が 2 つある列 (弥生販売 27 の売上の 39 列目「伝票区分」) は別の名前にする。空白・予備の列には無い (null)。
        /// </summary>
        public string? Key { get; }

        /// <summary>値の種類。</summary>
        public YayoiHanbaiValueType ValueType { get; }

        /// <summary>
        /// 半角桁数 (項目一覧の値)。文字は Shift-JIS (CP932) のバイト数、数字は数字の桁数 (符号と小数点を除く)、日付は 8。
        /// 項目一覧に書いていなければ null (見ない)。書くときだけ検査する (切り捨てない)。
        /// </summary>
        public int? MaxLength { get; }

        /// <summary>弥生への取り込みで必須 (項目一覧の条件の「必須」)。書くときに検査する。</summary>
        public bool Required { get; }

        /// <summary>弥生が出力するだけの列 (項目一覧の「エクスポートのみ」)。書くときは空にする。</summary>
        public bool ExportOnly { get; }

        /// <summary>項目一覧から決めきれなかった点 (null なら項目一覧のとおり)。弥生の実物で確かめるまで残す。</summary>
        public string? Unverified { get; }

        public YayoiHanbaiColumn(int number, string name, YayoiHanbaiValueType valueType, int? maxLength = null,
            bool required = false, bool exportOnly = false, string? key = null, string? unverified = null)
        {
            if (number < 1) throw new ArgumentOutOfRangeException(nameof(number));
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("The column name is empty.", nameof(name));
            Number = number;
            Name = name;
            ValueType = valueType;
            Key = valueType == YayoiHanbaiValueType.Blank ? null : (key ?? name);
            MaxLength = valueType == YayoiHanbaiValueType.Date ? 8 : maxLength;
            Required = required;
            ExportOnly = exportOnly;
            Unverified = unverified;
        }
    }

    /// <summary>
    /// 弥生販売のファイル 1 種類の列の並び (レイアウトの定義)。版が変われば、項目一覧から新しい定義を作って渡す。
    /// 行の型 (<see cref="YayoiHanbaiCustomer"/> など) は列を <see cref="YayoiHanbaiColumn.Key"/> で引くので、列の位置が変わっても名前が同じなら同じ型で読める。
    /// </summary>
    public sealed class YayoiHanbaiRecordLayout
    {
        /// <summary>種類。</summary>
        public YayoiHanbaiRecordKind Kind { get; }

        /// <summary>見出し (項目一覧の表の名前)。</summary>
        public string Title { get; }

        /// <summary>列 (番号の順。1 から抜けなく)。</summary>
        public IReadOnlyList<YayoiHanbaiColumn> Columns { get; }

        /// <summary>弥生販売がこの形で出力できる (このライブラリで読める)。</summary>
        public bool CanRead { get; }

        /// <summary>弥生販売がこの形を取り込める (このライブラリで書ける)。</summary>
        public bool CanWrite { get; }

        /// <summary>伝票区分の値 (受注 21・売上 24)。伝票でない種類では null。ほかの値の行はエラー。</summary>
        public int? SlipTypeCode { get; }

        /// <summary>明細区分の値の候補。伝票でない種類では空。ほかの値の行はエラー。</summary>
        public IReadOnlyList<int> LineTypeCodes { get; }

        /// <summary>表全体で決めきれなかった点 (null なら無し)。</summary>
        public string? Unverified { get; }

        public YayoiHanbaiRecordLayout(YayoiHanbaiRecordKind kind, string title, IEnumerable<YayoiHanbaiColumn> columns,
            bool canRead, bool canWrite, int? slipTypeCode = null, IEnumerable<int>? lineTypeCodes = null, string? unverified = null)
        {
            Kind = kind;
            Title = title;
            Columns = columns.OrderBy(e => e.Number).ToList();
            CanRead = canRead;
            CanWrite = canWrite;
            SlipTypeCode = slipTypeCode;
            LineTypeCodes = (lineTypeCodes ?? []).Distinct().ToList();
            Unverified = unverified;
            HanbaiKeys.Validate(this);
            _byKey = Columns.Where(e => e.Key != null).ToDictionary(e => e.Key!, StringComparer.Ordinal);
        }

        readonly Dictionary<string, YayoiHanbaiColumn> _byKey;

        /// <summary>キーで列を引く。無ければ null。</summary>
        public YayoiHanbaiColumn? FindColumn(string key) => _byKey.TryGetValue(key, out var column) ? column : null;

        /// <summary>伝票 (受注・売上) の種類か。</summary>
        public bool IsSlip => Kind == YayoiHanbaiRecordKind.OrderLine || Kind == YayoiHanbaiRecordKind.SalesLine;
    }

    /// <summary>
    /// 弥生販売の版ごとのレイアウト (種類ごとの列の並び) の組。組み込みは <see cref="Hanbai27"/> だけ。
    /// ほかの版は、その版の項目一覧から <see cref="YayoiHanbaiRecordLayout"/> を作って組にして渡す。
    /// </summary>
    public sealed class YayoiHanbaiLayout
    {
        /// <summary>名前 (例: "弥生販売 27")。</summary>
        public string Name { get; }

        /// <summary>種類ごとのレイアウト。</summary>
        public IReadOnlyList<YayoiHanbaiRecordLayout> Records { get; }

        public YayoiHanbaiLayout(string name, IEnumerable<YayoiHanbaiRecordLayout> records)
        {
            Name = name;
            Records = records.ToList();
            var duplicated = Records.GroupBy(e => e.Kind).FirstOrDefault(e => e.Count() > 1);
            if (duplicated != null) throw new ArgumentException($"The layout has more than one definition for {duplicated.Key}.", nameof(records));
        }

        /// <summary>種類のレイアウト。無ければ null。</summary>
        public YayoiHanbaiRecordLayout? Find(YayoiHanbaiRecordKind kind) => Records.FirstOrDefault(e => e.Kind == kind);

        /// <summary>
        /// 弥生販売 27 (Ver.30.0.1) の「インポート / エクスポート項目一覧」から起こしたレイアウト
        /// (得意先台帳 7–9 ページ・商品台帳 21 ページ・受注伝票 40–41 ページ・売上伝票 43–44 ページ)。
        /// 項目一覧から決めきれなかった点は列と表の <c>Unverified</c> にある。弥生販売の実物での確認はしていない。
        /// </summary>
        public static YayoiHanbaiLayout Hanbai27 { get; } = Hanbai27Layout.Create();
    }
}
