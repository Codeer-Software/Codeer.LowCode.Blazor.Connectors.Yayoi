using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>弥生販売のファイルから読んだ 1 行。型つきのプロパティのほかに、全部の列の値を <see cref="Values"/> で引ける。</summary>
    public abstract class YayoiHanbaiRow
    {
        /// <summary>ファイルの行 (1 から)。</summary>
        public int LineNumber { get; }

        /// <summary>
        /// 全部の列の値 (キー = <see cref="YayoiHanbaiColumn.Key"/>。値はファイルの文字のまま。空の列は長さ 0 の文字)。空白・予備の列は入らない。
        /// </summary>
        public IReadOnlyDictionary<string, string> Values { get; }

        private protected YayoiHanbaiRow(int lineNumber, IReadOnlyDictionary<string, string> values)
        {
            LineNumber = lineNumber;
            Values = values;
        }

        /// <summary>列の文字 (レイアウトに無い列は長さ 0 の文字)。</summary>
        private protected string Text(string key) => Values.TryGetValue(key, out var value) ? value : "";
    }

    /// <summary>得意先台帳の 1 行。コードは文字のまま (先頭のゼロを残す)。</summary>
    public sealed class YayoiHanbaiCustomer : YayoiHanbaiRow
    {
        /// <summary>得意先コード。</summary>
        public string Code { get; }
        /// <summary>得意先名称。</summary>
        public string Name { get; }
        /// <summary>得意先フリガナ。</summary>
        public string Kana { get; }
        /// <summary>得意先略称。</summary>
        public string ShortName { get; }
        /// <summary>郵便番号。</summary>
        public string PostalCode { get; }
        /// <summary>住所1。</summary>
        public string Address1 { get; }
        /// <summary>住所2。</summary>
        public string Address2 { get; }
        /// <summary>TEL。</summary>
        public string Tel { get; }
        /// <summary>FAX。</summary>
        public string Fax { get; }
        /// <summary>請求先コード。</summary>
        public string BillingCustomerCode { get; }

        internal YayoiHanbaiCustomer(int lineNumber, IReadOnlyDictionary<string, string> values) : base(lineNumber, values)
        {
            Code = Text(HanbaiKeys.CustomerCode);
            Name = Text(HanbaiKeys.CustomerName);
            Kana = Text(HanbaiKeys.CustomerKana);
            ShortName = Text(HanbaiKeys.CustomerShortName);
            PostalCode = Text(HanbaiKeys.PostalCode);
            Address1 = Text(HanbaiKeys.Address1);
            Address2 = Text(HanbaiKeys.Address2);
            Tel = Text(HanbaiKeys.Tel);
            Fax = Text(HanbaiKeys.Fax);
            BillingCustomerCode = Text(HanbaiKeys.BillingCustomerCode);
        }
    }

    /// <summary>商品台帳の 1 行。</summary>
    public sealed class YayoiHanbaiProduct : YayoiHanbaiRow
    {
        /// <summary>商品コード。</summary>
        public string Code { get; }
        /// <summary>商品名称。</summary>
        public string Name { get; }
        /// <summary>商品フリガナ。</summary>
        public string Kana { get; }
        /// <summary>規格・型番。</summary>
        public string ModelNumber { get; }
        /// <summary>単位。</summary>
        public string Unit { get; }
        /// <summary>課税区分 (1: 課税・2: 課税(自)・3: 課税(軽)・8: 非課税・9: 対象外)。空なら null。</summary>
        public int? TaxCategory { get; }

        internal YayoiHanbaiProduct(int lineNumber, IReadOnlyDictionary<string, string> values) : base(lineNumber, values)
        {
            Code = Text(HanbaiKeys.ProductCode);
            Name = Text(HanbaiKeys.ProductName);
            Kana = Text(HanbaiKeys.ProductKana);
            ModelNumber = Text(HanbaiKeys.ModelNumber);
            Unit = Text(HanbaiKeys.Unit);
            TaxCategory = HanbaiValues.ParseOptionalInt(Text(HanbaiKeys.TaxCategory));
        }
    }

    /// <summary>受注・売上の明細の 1 行 (伝票の項目は明細の行ごとに繰り返し出力される)。</summary>
    public sealed class YayoiHanbaiSlipLine : YayoiHanbaiRow
    {
        /// <summary>受注 (<see cref="YayoiHanbaiRecordKind.OrderLine"/>) か売上 (<see cref="YayoiHanbaiRecordKind.SalesLine"/>) か。</summary>
        public YayoiHanbaiRecordKind Kind { get; }
        /// <summary>削除マーク。</summary>
        public int DeleteMark { get; }
        /// <summary>伝票日付。</summary>
        public DateOnly SlipDate { get; }
        /// <summary>伝票番号 (文字のまま。売上では空があり得る)。</summary>
        public string SlipNumber { get; }
        /// <summary>伝票区分 (受注 21・売上 24)。</summary>
        public int SlipType { get; }
        /// <summary>取引区分。</summary>
        public int? TradeType { get; }
        /// <summary>税転嫁。</summary>
        public int? TaxTransfer { get; }
        /// <summary>得意先コード。</summary>
        public string CustomerCode { get; }
        /// <summary>得意先名称。</summary>
        public string CustomerName { get; }
        /// <summary>納入先コード。</summary>
        public string DeliveryCode { get; }
        /// <summary>担当者コード。</summary>
        public string StaffCode { get; }
        /// <summary>行番号 (伝票ごとに 1 から)。</summary>
        public int LineNo { get; }
        /// <summary>明細区分 (0: 伝票摘要・1: 通常・2: 返品 (売上)・3: 値引・4: 諸経費・5: 摘要・6: メモ・9: 手入力消費税・99: 伝票消費税)。行の種類で列の意味が変わる。</summary>
        public int LineType { get; }
        /// <summary>商品コード。</summary>
        public string ProductCode { get; }
        /// <summary>商品名 (売上は「商品名/入金内容」)。</summary>
        public string ProductName { get; }
        /// <summary>課税区分。</summary>
        public int? TaxCategory { get; }
        /// <summary>単位。</summary>
        public string Unit { get; }
        /// <summary>数量。</summary>
        public decimal? Quantity { get; }
        /// <summary>単価。</summary>
        public decimal? UnitPrice { get; }
        /// <summary>金額。</summary>
        public decimal? Amount { get; }
        /// <summary>税抜額。</summary>
        public decimal? TaxExcludedAmount { get; }
        /// <summary>備考。</summary>
        public string Remarks { get; }
        /// <summary>納入期日。</summary>
        public DateOnly? DeliveryDueDate { get; }

        internal YayoiHanbaiSlipLine(YayoiHanbaiRecordKind kind, int lineNumber, IReadOnlyDictionary<string, string> values) : base(lineNumber, values)
        {
            Kind = kind;
            DeleteMark = HanbaiValues.ParseInt(Text(HanbaiKeys.DeleteMark));
            SlipDate = HanbaiValues.ParseDate(Text(HanbaiKeys.SlipDate))!.Value;
            SlipNumber = Text(HanbaiKeys.SlipNumber);
            SlipType = HanbaiValues.ParseInt(Text(HanbaiKeys.SlipType));
            TradeType = HanbaiValues.ParseOptionalInt(Text(HanbaiKeys.TradeType));
            TaxTransfer = HanbaiValues.ParseOptionalInt(Text(HanbaiKeys.TaxTransfer));
            CustomerCode = Text(HanbaiKeys.CustomerCode);
            CustomerName = Text(HanbaiKeys.CustomerName);
            DeliveryCode = Text(HanbaiKeys.DeliveryCode);
            StaffCode = Text(HanbaiKeys.StaffCode);
            LineNo = HanbaiValues.ParseInt(Text(HanbaiKeys.LineNo));
            LineType = HanbaiValues.ParseInt(Text(HanbaiKeys.LineType));
            ProductCode = Text(HanbaiKeys.ProductCode);
            ProductName = Values.ContainsKey(HanbaiKeys.LineProductName) ? Text(HanbaiKeys.LineProductName) : Text(HanbaiKeys.SalesLineProductName);
            TaxCategory = HanbaiValues.ParseOptionalInt(Text(HanbaiKeys.TaxCategory));
            Unit = Text(HanbaiKeys.Unit);
            Quantity = HanbaiValues.ParseOptionalDecimal(Text(HanbaiKeys.Quantity));
            UnitPrice = HanbaiValues.ParseOptionalDecimal(Text(HanbaiKeys.UnitPrice));
            Amount = HanbaiValues.ParseOptionalDecimal(Text(HanbaiKeys.Amount));
            TaxExcludedAmount = HanbaiValues.ParseOptionalDecimal(Text(HanbaiKeys.TaxExcludedAmount));
            Remarks = Text(HanbaiKeys.Remarks);
            DeliveryDueDate = HanbaiValues.ParseDate(Text(HanbaiKeys.DeliveryDueDate));
        }
    }

    /// <summary>伝票 1 枚 (明細の行を束ねたもの)。伝票の項目は 1 行目の値。</summary>
    public sealed class YayoiHanbaiSlip
    {
        /// <summary>伝票番号。</summary>
        public string SlipNumber => Lines[0].SlipNumber;
        /// <summary>伝票日付。</summary>
        public DateOnly SlipDate => Lines[0].SlipDate;
        /// <summary>得意先コード。</summary>
        public string CustomerCode => Lines[0].CustomerCode;
        /// <summary>明細 (行番号の順)。</summary>
        public IReadOnlyList<YayoiHanbaiSlipLine> Lines { get; }
        /// <summary>明細の金額の合計 (明細区分を問わない単純な合計。空は 0)。</summary>
        public decimal TotalAmount { get; }

        internal YayoiHanbaiSlip(IReadOnlyList<YayoiHanbaiSlipLine> lines)
        {
            Lines = lines;
            TotalAmount = HanbaiValues.SumOrZero(lines.Select(e => e.Amount));
        }
    }

    /// <summary>得意先台帳のファイルの中身 (合格したもの)。</summary>
    public sealed class YayoiHanbaiCustomerFile
    {
        /// <summary>行 (ファイルの順)。</summary>
        public IReadOnlyList<YayoiHanbaiCustomer> Rows { get; }

        internal YayoiHanbaiCustomerFile(IReadOnlyList<YayoiHanbaiCustomer> rows) => Rows = rows;
    }

    /// <summary>商品台帳のファイルの中身 (合格したもの)。</summary>
    public sealed class YayoiHanbaiProductFile
    {
        /// <summary>行 (ファイルの順)。</summary>
        public IReadOnlyList<YayoiHanbaiProduct> Rows { get; }

        internal YayoiHanbaiProductFile(IReadOnlyList<YayoiHanbaiProduct> rows) => Rows = rows;
    }

    /// <summary>受注の明細のファイルの中身 (合格したもの)。受注番号は弥生販売で重複しないので、伝票番号で伝票に束ねる。</summary>
    public sealed class YayoiHanbaiOrderFile
    {
        /// <summary>明細 (ファイルの順)。</summary>
        public IReadOnlyList<YayoiHanbaiSlipLine> Lines { get; }
        /// <summary>伝票 (ファイルの順)。</summary>
        public IReadOnlyList<YayoiHanbaiSlip> Slips { get; }
        /// <summary>全部の明細の金額の合計。</summary>
        public decimal TotalAmount { get; }

        internal YayoiHanbaiOrderFile(IReadOnlyList<YayoiHanbaiSlipLine> lines, IReadOnlyList<YayoiHanbaiSlip> slips)
        {
            Lines = lines;
            Slips = slips;
            TotalAmount = HanbaiValues.SumOrZero(lines.Select(e => e.Amount));
        }
    }

    /// <summary>
    /// 売上の明細のファイルの中身 (合格したもの)。売上は同じ番号の別の伝票があり得るので、伝票番号だけでは束ねない。
    /// 行番号が 1 に戻る所を伝票の境目とし、境目の中で伝票の項目 (番号・日付・得意先) が食い違うときは束ねない (<see cref="Slips"/> は null)。
    /// </summary>
    public sealed class YayoiHanbaiSalesFile
    {
        /// <summary>明細 (ファイルの順)。</summary>
        public IReadOnlyList<YayoiHanbaiSlipLine> Lines { get; }
        /// <summary>伝票 (行番号の戻りで分けたもの)。境目が決まらなければ null (明細の並びのまま使う)。</summary>
        public IReadOnlyList<YayoiHanbaiSlip>? Slips { get; }
        /// <summary>全部の明細の金額の合計。</summary>
        public decimal TotalAmount { get; }

        internal YayoiHanbaiSalesFile(IReadOnlyList<YayoiHanbaiSlipLine> lines, IReadOnlyList<YayoiHanbaiSlip>? slips)
        {
            Lines = lines;
            Slips = slips;
            TotalAmount = HanbaiValues.SumOrZero(lines.Select(e => e.Amount));
        }
    }
}
