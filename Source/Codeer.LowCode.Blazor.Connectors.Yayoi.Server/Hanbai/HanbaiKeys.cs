namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai
{
    /// <summary>
    /// 行の型が引く列のキー (項目一覧の項目名)。レイアウトの定義が持たなければならないキーと、その値の種類もここで決める。
    /// </summary>
    static class HanbaiKeys
    {
        //得意先台帳
        public const string CustomerCode = "得意先コード";
        public const string CustomerName = "得意先名称";
        public const string CustomerKana = "得意先フリガナ";
        public const string CustomerShortName = "得意先略称";
        public const string PostalCode = "郵便番号";
        public const string Address1 = "住所1";
        public const string Address2 = "住所2";
        public const string Tel = "TEL";
        public const string Fax = "FAX";
        public const string BillingCustomerCode = "請求先コード";

        //商品台帳
        public const string ProductCode = "商品コード";
        public const string ProductName = "商品名称";
        public const string ProductKana = "商品フリガナ";
        public const string ModelNumber = "規格・型番";
        public const string Unit = "単位";
        public const string TaxCategory = "課税区分";

        //伝票 (受注・売上)
        public const string DeleteMark = "削除マーク";
        public const string SlipDate = "伝票日付";
        public const string SlipNumber = "伝票番号";
        public const string SlipType = "伝票区分";
        public const string TradeType = "取引区分";
        public const string TaxTransfer = "税転嫁";
        public const string AmountRounding = "金額端数処理";
        public const string TaxRounding = "税端数処理";
        public const string DeliveryCode = "納入先コード";
        public const string StaffCode = "担当者コード";
        public const string LineNo = "行番号";
        public const string LineType = "明細区分";
        public const string LineProductName = "商品名";
        public const string SalesLineProductName = "商品名/入金内容";
        public const string WarehouseCode = "倉庫コード";
        public const string Quantity = "数量";
        public const string UnitPrice = "単価";
        public const string Amount = "金額";
        public const string TaxExcludedAmount = "税抜額";
        public const string Remarks = "備考";
        public const string DeliveryDueDate = "納入期日";
        public const string ClosingFlag = "締めフラグ";
        public const string CollectionDueDate = "回収予定日";
        public const string PaymentTypeCode = "入金区分コード";
        public const string QuantityDecimals = "数量小数桁";
        public const string UnitPriceDecimals = "単価小数桁";

        /// <summary>種類ごとに、レイアウトが必ず持つキーと値の種類 (読み・書きの手順が使う)。</summary>
        public static IReadOnlyList<(string Key, YayoiHanbaiValueType Type)> Essential(YayoiHanbaiRecordKind kind) => kind switch
        {
            YayoiHanbaiRecordKind.Customer => [(CustomerCode, YayoiHanbaiValueType.Text)],
            YayoiHanbaiRecordKind.Product => [(ProductCode, YayoiHanbaiValueType.Text)],
            _ =>
            [
                (DeleteMark, YayoiHanbaiValueType.Number),
                (SlipDate, YayoiHanbaiValueType.Date),
                (SlipNumber, YayoiHanbaiValueType.Number),
                (SlipType, YayoiHanbaiValueType.Number),
                (CustomerCode, YayoiHanbaiValueType.Text),
                (LineNo, YayoiHanbaiValueType.Number),
                (LineType, YayoiHanbaiValueType.Number),
                (ProductCode, YayoiHanbaiValueType.Text),
                (Amount, YayoiHanbaiValueType.Number),
            ],
        };

        /// <summary>読むときに空を許さないキー (項目一覧の「必須」は取り込みの条件なので、読むときはこれだけを見る)。</summary>
        public static IReadOnlyList<string> RequiredOnRead(YayoiHanbaiRecordKind kind) => kind switch
        {
            YayoiHanbaiRecordKind.Customer => [CustomerCode],
            YayoiHanbaiRecordKind.Product => [ProductCode],
            YayoiHanbaiRecordKind.OrderLine => [DeleteMark, SlipDate, SlipNumber, SlipType, CustomerCode, LineNo, LineType],
            //売上の伝票番号は空がある (項目一覧: 「空白」の場合 "00000000")
            _ => [DeleteMark, SlipDate, SlipType, CustomerCode, LineNo, LineType],
        };

        /// <summary>
        /// 商品コードを空にできない明細区分 (通常・返品)。摘要・値引・税の行などは商品コードが空のことがある、と読んだ (未確認)。
        /// </summary>
        public static readonly IReadOnlySet<int> ProductLineTypes = new HashSet<int> { 1, 2 };

        /// <summary>レイアウトの定義の誤りを例外にする。</summary>
        public static void Validate(YayoiHanbaiRecordLayout layout)
        {
            var columns = layout.Columns;
            if (columns.Count == 0) throw new ArgumentException($"The layout of {layout.Kind} has no columns.");
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i].Number != i + 1) throw new ArgumentException($"The columns of {layout.Kind} must be numbered from 1 without gaps (column {i + 1}).");
            }
            var duplicated = columns.Where(e => e.Key != null).GroupBy(e => e.Key, StringComparer.Ordinal).FirstOrDefault(e => e.Count() > 1);
            if (duplicated != null) throw new ArgumentException($"The layout of {layout.Kind} has the key '{duplicated.Key}' more than once. Give one of them another key.");
            foreach (var (key, type) in Essential(layout.Kind))
            {
                var column = columns.FirstOrDefault(e => e.Key == key);
                if (column == null) throw new ArgumentException($"The layout of {layout.Kind} needs the column '{key}'.");
                if (column.ValueType != type) throw new ArgumentException($"The column '{key}' of {layout.Kind} must be {type}.");
            }
            if (layout.IsSlip)
            {
                if (layout.SlipTypeCode == null) throw new ArgumentException($"The layout of {layout.Kind} needs the slip type code.");
                if (layout.LineTypeCodes.Count == 0) throw new ArgumentException($"The layout of {layout.Kind} needs the line type codes.");
            }
        }
    }
}
