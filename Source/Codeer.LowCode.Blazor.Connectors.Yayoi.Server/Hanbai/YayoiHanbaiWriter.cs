using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.YayoiFiles;
using System.Globalization;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// 弥生販売に取り込ませるファイルを書く。受注伝票 (新規の受注)・売上伝票・得意先台帳・商品台帳。
    /// 表せない文字は「?」に置き換えず、長すぎる値は切り捨てずにエラーにする。エラーが 1 つでもあればファイルは作らない。
    /// 書いたファイルを弥生販売が取り込んだかはこのライブラリには分からない (結果の照合はホストと利用者の仕事)。
    /// </summary>
    public static class YayoiHanbaiWriter
    {
        //プロパティから書く列 (Values では指定できない)
        static readonly HashSet<string> OrderKeys = new(StringComparer.Ordinal)
        {
            HanbaiKeys.DeleteMark, HanbaiKeys.SlipDate, HanbaiKeys.SlipNumber, HanbaiKeys.SlipType, HanbaiKeys.TradeType,
            HanbaiKeys.TaxTransfer, HanbaiKeys.AmountRounding, HanbaiKeys.TaxRounding, HanbaiKeys.CustomerCode,
            HanbaiKeys.DeliveryCode, HanbaiKeys.StaffCode, HanbaiKeys.CustomerName, HanbaiKeys.DeliveryDueDate,
            HanbaiKeys.LineNo, HanbaiKeys.LineType, HanbaiKeys.ProductCode, HanbaiKeys.LineProductName, HanbaiKeys.TaxCategory,
            HanbaiKeys.Unit, HanbaiKeys.Quantity, HanbaiKeys.UnitPrice, HanbaiKeys.Amount, HanbaiKeys.WarehouseCode, HanbaiKeys.Remarks,
        };

        static readonly HashSet<string> SaleKeys = new(StringComparer.Ordinal)
        {
            HanbaiKeys.DeleteMark, HanbaiKeys.ClosingFlag, HanbaiKeys.SlipDate, HanbaiKeys.SlipNumber, HanbaiKeys.SlipType, HanbaiKeys.TradeType,
            HanbaiKeys.TaxTransfer, HanbaiKeys.AmountRounding, HanbaiKeys.TaxRounding, HanbaiKeys.CustomerCode,
            HanbaiKeys.DeliveryCode, HanbaiKeys.StaffCode, HanbaiKeys.CustomerName, HanbaiKeys.DeliveryDueDate, HanbaiKeys.CollectionDueDate,
            HanbaiKeys.LineNo, HanbaiKeys.LineType, HanbaiKeys.ProductCode, HanbaiKeys.SalesLineProductName, HanbaiKeys.TaxCategory,
            HanbaiKeys.Unit, HanbaiKeys.Quantity, HanbaiKeys.UnitPrice, HanbaiKeys.Amount, HanbaiKeys.WarehouseCode, HanbaiKeys.Remarks,
        };

        //売上の取り込みでは空にする列 (項目一覧 43 ページ: 入金区分コードは「インポートの場合は「空白」」と読んだ)
        static readonly HashSet<string> SaleImportBlankKeys = new(StringComparer.Ordinal) { HanbaiKeys.PaymentTypeCode };

        static readonly HashSet<string> CustomerKeys = new(StringComparer.Ordinal)
        {
            HanbaiKeys.CustomerCode, HanbaiKeys.CustomerName, HanbaiKeys.CustomerKana, HanbaiKeys.CustomerShortName, HanbaiKeys.PostalCode,
            HanbaiKeys.Address1, HanbaiKeys.Address2, HanbaiKeys.Tel, HanbaiKeys.Fax, HanbaiKeys.BillingCustomerCode,
        };

        static readonly HashSet<string> ProductKeys = new(StringComparer.Ordinal)
        {
            HanbaiKeys.ProductCode, HanbaiKeys.ProductName, HanbaiKeys.ProductKana, HanbaiKeys.ModelNumber, HanbaiKeys.Unit, HanbaiKeys.TaxCategory,
        };

        const int MaxLinesPerSlip = 100;
        const int MaxDecimalPlaces = 4;
        const int TradeTypePerInvoice = 4;

        // ---------------------------------------------------------------- 受注・売上

        /// <summary>
        /// 受注伝票の取り込みファイルを書く (弥生販売の「伝票インポート → 受注伝票」に渡すもの)。
        /// 受注番号は弥生販売で使っていない番号にする (重複は弥生販売が拒否する。ファイルの中の重複はエラー)。
        /// </summary>
        /// <param name="orders">受注伝票 (この順に書く)。</param>
        /// <param name="layout">レイアウト (既定は弥生販売 27)。受注を書けない (<see cref="YayoiHanbaiRecordLayout.CanWrite"/> が false) レイアウトは例外。</param>
        public static YayoiHanbaiWriteResult WriteOrders(IEnumerable<YayoiHanbaiOrder> orders, YayoiHanbaiLayout? layout = null)
        {
            ArgumentNullException.ThrowIfNull(orders);
            layout ??= YayoiHanbaiLayout.Hanbai27;
            var recordLayout = WritableLayout(layout, YayoiHanbaiRecordKind.OrderLine, "orders");
            var slips = orders.Select(order =>
            {
                ArgumentNullException.ThrowIfNull(order, nameof(orders));
                var header = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [HanbaiKeys.TradeType] = Int(order.TradeType),
                    [HanbaiKeys.TaxTransfer] = Int(order.TaxTransfer),
                    [HanbaiKeys.AmountRounding] = Int(order.AmountRounding),
                    [HanbaiKeys.TaxRounding] = Int(order.TaxRounding),
                    [HanbaiKeys.CustomerCode] = order.CustomerCode ?? "",
                    [HanbaiKeys.DeliveryDueDate] = HanbaiValues.FormatDate(order.DeliveryDueDate),
                };
                SetOptional(header, HanbaiKeys.DeliveryCode, order.DeliveryCode);
                SetOptional(header, HanbaiKeys.StaffCode, order.StaffCode);
                SetOptional(header, HanbaiKeys.CustomerName, order.CustomerName);
                var slip = new SlipInput(order.SlipNumber, order.SlipDate, header, order.Values, order.Lines?.Select(line =>
                {
                    ArgumentNullException.ThrowIfNull(line, nameof(orders));
                    return Line(line.LineType, line.ProductCode, line.TaxCategory, HanbaiKeys.LineProductName, line.ProductName, line.Unit,
                        line.WarehouseCode, line.Remarks, line.Quantity, line.UnitPrice, line.Amount, line.Values);
                }).ToList());
                if (order.DeliveryDueDate < order.SlipDate)
                    slip.Checks.Add((YayoiFileErrorKind.InvalidDate, "The delivery due date must not be before the slip date.", HanbaiKeys.DeliveryDueDate));
                return slip;
            });
            return WriteSlips(layout, recordLayout, slips, OrderKeys, new HashSet<string>(), rejectDuplicateNumbers: true, checkDecimalDigits: false);
        }

        /// <summary>
        /// 売上伝票の取り込みファイルを書く (弥生販売の「伝票インポート → 売上伝票」に渡すもの)。
        /// <b>弥生販売は売上の同じ伝票番号を受け付ける</b> (受注と違い拒否しない)。同じファイルを二度取り込むと売上が二重に登録されるので、
        /// 取り込んだかの記録と二度目を止めるのはホストの仕事。このライブラリはファイルの中の番号の重複もエラーにしない。
        /// 伝票の境目を弥生販売が何で決めるか (行番号が 1 に戻る所か・伝票の項目の変わり目か) は未確認。
        /// </summary>
        /// <param name="sales">売上伝票 (この順に書く)。</param>
        /// <param name="layout">レイアウト (既定は弥生販売 27)。売上を書けないレイアウトは例外。</param>
        public static YayoiHanbaiWriteResult WriteSales(IEnumerable<YayoiHanbaiSale> sales, YayoiHanbaiLayout? layout = null)
        {
            ArgumentNullException.ThrowIfNull(sales);
            layout ??= YayoiHanbaiLayout.Hanbai27;
            var recordLayout = WritableLayout(layout, YayoiHanbaiRecordKind.SalesLine, "sales");
            var slips = sales.Select(sale =>
            {
                ArgumentNullException.ThrowIfNull(sale, nameof(sales));
                var header = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [HanbaiKeys.ClosingFlag] = Int(sale.ClosingFlag),
                    [HanbaiKeys.TradeType] = Int(sale.TradeType),
                    [HanbaiKeys.TaxTransfer] = Int(sale.TaxTransfer),
                    [HanbaiKeys.AmountRounding] = Int(sale.AmountRounding),
                    [HanbaiKeys.TaxRounding] = Int(sale.TaxRounding),
                    [HanbaiKeys.CustomerCode] = sale.CustomerCode ?? "",
                };
                if (sale.DeliveryDueDate is { } due) header[HanbaiKeys.DeliveryDueDate] = HanbaiValues.FormatDate(due);
                if (sale.CollectionDueDate is { } collection) header[HanbaiKeys.CollectionDueDate] = HanbaiValues.FormatDate(collection);
                SetOptional(header, HanbaiKeys.DeliveryCode, sale.DeliveryCode);
                SetOptional(header, HanbaiKeys.StaffCode, sale.StaffCode);
                SetOptional(header, HanbaiKeys.CustomerName, sale.CustomerName);
                var slip = new SlipInput(sale.SlipNumber, sale.SlipDate, header, sale.Values, sale.Lines?.Select(line =>
                {
                    ArgumentNullException.ThrowIfNull(line, nameof(sales));
                    return Line(line.LineType, line.ProductCode, line.TaxCategory, HanbaiKeys.SalesLineProductName, line.ProductName, line.Unit,
                        line.WarehouseCode, line.Remarks, line.Quantity, line.UnitPrice, line.Amount, line.Values);
                }).ToList());
                //回収予定日は都度請求のときだけ取り込まれる (項目一覧 44 ページ)
                if (sale.CollectionDueDate != null && sale.TradeType != TradeTypePerInvoice)
                    slip.Checks.Add((YayoiFileErrorKind.InvalidValue, $"The collection due date is imported only when the trade type is {TradeTypePerInvoice} (per-invoice billing).", HanbaiKeys.CollectionDueDate));
                return slip;
            });
            return WriteSlips(layout, recordLayout, slips, SaleKeys, SaleImportBlankKeys, rejectDuplicateNumbers: false, checkDecimalDigits: true);
        }

        //伝票 1 枚 (受注・売上に共通の形)。Header はプロパティから書く伝票の列 (削除マーク・伝票日付・伝票番号・伝票区分は WriteSlips が入れる)
        sealed record SlipInput(string? SlipNumber, DateOnly SlipDate, Dictionary<string, string> Header, IReadOnlyDictionary<string, string>? Values, List<LineInput>? Lines)
        {
            public List<(YayoiFileErrorKind Kind, string Message, string Key)> Checks { get; } = new();
        }

        sealed record LineInput(int LineType, Dictionary<string, string> Fixed, decimal? Quantity, decimal? UnitPrice, decimal? Amount, IReadOnlyDictionary<string, string>? Values);

        static LineInput Line(int lineType, string? productCode, int taxCategory, string productNameKey, string? productName, string? unit, string? warehouseCode, string? remarks,
            decimal? quantity, decimal? unitPrice, decimal? amount, IReadOnlyDictionary<string, string>? values)
        {
            var fixedValues = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [HanbaiKeys.LineType] = Int(lineType),
                [HanbaiKeys.ProductCode] = productCode ?? "",
                [HanbaiKeys.TaxCategory] = Int(taxCategory),
            };
            SetOptional(fixedValues, productNameKey, productName);
            SetOptional(fixedValues, HanbaiKeys.Unit, unit);
            SetOptional(fixedValues, HanbaiKeys.WarehouseCode, warehouseCode);
            SetOptional(fixedValues, HanbaiKeys.Remarks, remarks);
            return new LineInput(lineType, fixedValues, quantity, unitPrice, amount, values);
        }

        static YayoiHanbaiRecordLayout WritableLayout(YayoiHanbaiLayout layout, YayoiHanbaiRecordKind kind, string what)
        {
            var recordLayout = layout.Find(kind) ?? throw new NotSupportedException($"The layout '{layout.Name}' has no definition for {what}.");
            if (!recordLayout.CanWrite) throw new NotSupportedException($"The layout '{layout.Name}' cannot write {what} (Yayoi does not import it).");
            return recordLayout;
        }

        static YayoiHanbaiWriteResult WriteSlips(YayoiHanbaiLayout layout, YayoiHanbaiRecordLayout recordLayout, IEnumerable<SlipInput> slips,
            HashSet<string> managedKeys, HashSet<string> importBlankKeys, bool rejectDuplicateNumbers, bool checkDecimalDigits)
        {
            var errors = new List<YayoiFileError>();
            var lines = new List<string>();
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            var slipCount = 0;
            var total = 0m;
            var slipIndex = -1;
            foreach (var slip in slips)
            {
                slipIndex++;
                slipCount++;
                var index = slipIndex;
                YayoiFileError SlipError(YayoiFileErrorKind kind, string message, string? key = null)
                {
                    var column = key == null ? null : recordLayout.FindColumn(key);
                    return new(kind, message) { SourceIndex = index, ColumnNumber = column?.Number, ColumnName = column?.Name };
                }

                //伝票番号 (数字だけ・桁・受注はファイルの中の重複)
                var slipNumber = slip.SlipNumber ?? "";
                var slipNumberColumn = recordLayout.FindColumn(HanbaiKeys.SlipNumber)!;
                if (slipNumber.Length != 0 && !HanbaiValues.IsDigits(slipNumber))
                {
                    errors.Add(SlipError(YayoiFileErrorKind.InvalidNumber, "The slip number must be half-width digits only.", HanbaiKeys.SlipNumber));
                }
                else if (slipNumber.Length != 0)
                {
                    if (slipNumberColumn.MaxLength != null && slipNumber.Length > slipNumberColumn.MaxLength)
                    {
                        errors.Add(SlipError(YayoiFileErrorKind.TooLong, $"The slip number must be at most {slipNumberColumn.MaxLength} digits.", HanbaiKeys.SlipNumber));
                    }
                    var normalized = slipNumber.TrimStart('0');
                    if (rejectDuplicateNumbers && numbers.TryGetValue(normalized, out var first))
                    {
                        errors.Add(SlipError(YayoiFileErrorKind.DuplicateSlipNumber, $"The slip number is the same as the slip at index {first} (Yayoi rejects duplicated order numbers).", HanbaiKeys.SlipNumber));
                    }
                    else if (rejectDuplicateNumbers)
                    {
                        numbers[normalized] = index;
                    }
                }
                foreach (var (kind, message, key) in slip.Checks) errors.Add(SlipError(kind, message, key));
                var slipLines = slip.Lines ?? [];
                if (slipLines.Count == 0)
                {
                    errors.Add(SlipError(YayoiFileErrorKind.NoLines, "The slip has no lines."));
                    continue;
                }
                if (slipLines.Count > MaxLinesPerSlip)
                {
                    errors.Add(SlipError(YayoiFileErrorKind.TooManyLines, $"The slip has {slipLines.Count} lines, but a slip can have at most {MaxLinesPerSlip}."));
                    continue;
                }

                var header = new Dictionary<string, string>(slip.Header, StringComparer.Ordinal)
                {
                    [HanbaiKeys.DeleteMark] = "1",
                    [HanbaiKeys.SlipDate] = HanbaiValues.FormatDate(slip.SlipDate),
                    [HanbaiKeys.SlipNumber] = slipNumber,
                    [HanbaiKeys.SlipType] = recordLayout.SlipTypeCode!.Value.ToString(CultureInfo.InvariantCulture),
                };
                AddExtraValues(header, slip.Values, recordLayout, managedKeys, importBlankKeys, errors, e => SlipError(YayoiFileErrorKind.InvalidValue, e));

                for (var lineIndex = 0; lineIndex < slipLines.Count; lineIndex++)
                {
                    var line = slipLines[lineIndex];
                    var outputLine = lines.Count + 1;
                    var currentLineIndex = lineIndex;
                    YayoiFileError LineError(YayoiFileErrorKind kind, string message, string? key = null)
                    {
                        var column = key == null ? null : recordLayout.FindColumn(key);
                        return new(kind, message)
                        {
                            SourceIndex = index, SourceLineIndex = currentLineIndex, LineNumber = outputLine,
                            ColumnNumber = column?.Number, ColumnName = column?.Name,
                        };
                    }
                    var lineErrorCount = errors.Count;

                    var values = new Dictionary<string, string>(header, StringComparer.Ordinal) { [HanbaiKeys.LineNo] = Int(lineIndex + 1) };
                    foreach (var (key, value) in line.Fixed) values[key] = value;
                    if (!recordLayout.LineTypeCodes.Contains(line.LineType))
                    {
                        errors.Add(LineError(YayoiFileErrorKind.UnknownLineType, $"The line type is not one of {string.Join(", ", recordLayout.LineTypeCodes)}.", HanbaiKeys.LineType));
                    }
                    SetDecimal(values, HanbaiKeys.Quantity, line.Quantity, MaxDecimalPlaces, errors, LineError);
                    SetDecimal(values, HanbaiKeys.UnitPrice, line.UnitPrice, MaxDecimalPlaces, errors, LineError);
                    SetDecimal(values, HanbaiKeys.Amount, line.Amount, 0, errors, LineError);
                    AddExtraValues(values, line.Values, recordLayout, managedKeys, importBlankKeys, errors, e => LineError(YayoiFileErrorKind.InvalidValue, e));
                    //売上: 数量・単価の小数は「数量小数桁」「単価小数桁」(空は 0) までしか取り込まれない (項目一覧 44 ページ)
                    if (checkDecimalDigits)
                    {
                        CheckDecimalDigits(values, HanbaiKeys.Quantity, line.Quantity, HanbaiKeys.QuantityDecimals, errors, LineError);
                        CheckDecimalDigits(values, HanbaiKeys.UnitPrice, line.UnitPrice, HanbaiKeys.UnitPriceDecimals, errors, LineError);
                    }

                    //レイアウトに無い列を指定した
                    foreach (var key in values.Keys.Where(e => recordLayout.FindColumn(e) == null))
                    {
                        errors.Add(LineError(YayoiFileErrorKind.InvalidValue, $"The layout '{layout.Name}' has no column '{key}'."));
                    }
                    var fields = new List<string>(recordLayout.Columns.Count);
                    foreach (var column in recordLayout.Columns)
                    {
                        var value = column.Key != null && !column.ExportOnly && values.TryGetValue(column.Key, out var v) ? v : "";
                        //伝票の項目は明細の行ごとに同じなので、エラーは 1 行目でだけ伝える (2 行目以降で飛ばすのは、値が伝票の値と同じ列だけ。
                        //明細の Values で別の値にした列は、その行でも検査する)。伝票番号の数字と桁は上で見ている
                        var checkedAbove = column.Key == HanbaiKeys.SlipNumber && value.Length != 0;
                        var sameAsSlip = lineIndex != 0 && column.Key != null && header.TryGetValue(column.Key, out var slipValue) && slipValue == value;
                        if (!checkedAbove && !sameAsSlip) CheckValue(column, value, errors, LineError);
                        fields.Add(CsvBytes.Escape(value));
                    }
                    if (errors.Count == lineErrorCount) total += line.Amount ?? 0;
                    lines.Add(string.Join(",", fields));
                }
            }
            return Result(lines, errors, slipCount, total);
        }

        static void CheckDecimalDigits(Dictionary<string, string> values, string key, decimal? value, string digitsKey,
            List<YayoiFileError> errors, Func<YayoiFileErrorKind, string, string?, YayoiFileError> error)
        {
            if (value == null) return;
            var text = values.GetValueOrDefault(digitsKey) ?? "";
            //桁の列の値の誤り (数字でない・桁あふれ) は列の検査で伝える
            if (text.Length != 0 && (!HanbaiValues.IsDigits(text) || text.Length > 1)) return;
            var digits = text.Length == 0 ? 0 : HanbaiValues.ParseInt(text);
            if (HanbaiValues.Scale(value.Value) > digits)
            {
                errors.Add(error(YayoiFileErrorKind.InvalidNumber,
                    $"The value has more decimal places than '{digitsKey}' ({digits}). Set '{digitsKey}' in Values (Yayoi imports an empty value as 0).", key));
            }
        }

        // ---------------------------------------------------------------- 台帳

        /// <summary>
        /// 得意先台帳の取り込みファイルを書く (弥生販売の「インポート → 得意先台帳」に渡すもの)。結果の <see cref="YayoiHanbaiWriteResult.LineCount"/> は得意先の数。
        /// 取り込みで必須の列 (レイアウトの <see cref="YayoiHanbaiColumn.Required"/>) が空ならエラー。ファイルの中のコードの重複はエラー。
        /// </summary>
        /// <param name="customers">得意先 (この順に書く)。</param>
        /// <param name="layout">レイアウト (既定は弥生販売 27)。得意先を書けないレイアウトは例外。</param>
        public static YayoiHanbaiWriteResult WriteCustomers(IEnumerable<YayoiHanbaiCustomerEntry> customers, YayoiHanbaiLayout? layout = null)
        {
            ArgumentNullException.ThrowIfNull(customers);
            layout ??= YayoiHanbaiLayout.Hanbai27;
            var recordLayout = WritableLayout(layout, YayoiHanbaiRecordKind.Customer, "customers");
            return WriteLedger(layout, recordLayout, HanbaiKeys.CustomerCode, CustomerKeys, customers.Select(e =>
            {
                ArgumentNullException.ThrowIfNull(e, nameof(customers));
                var values = new Dictionary<string, string>(StringComparer.Ordinal) { [HanbaiKeys.CustomerCode] = e.Code ?? "" };
                SetOptional(values, HanbaiKeys.CustomerName, e.Name);
                SetOptional(values, HanbaiKeys.CustomerKana, e.Kana);
                SetOptional(values, HanbaiKeys.CustomerShortName, e.ShortName);
                SetOptional(values, HanbaiKeys.PostalCode, e.PostalCode);
                SetOptional(values, HanbaiKeys.Address1, e.Address1);
                SetOptional(values, HanbaiKeys.Address2, e.Address2);
                SetOptional(values, HanbaiKeys.Tel, e.Tel);
                SetOptional(values, HanbaiKeys.Fax, e.Fax);
                SetOptional(values, HanbaiKeys.BillingCustomerCode, e.BillingCustomerCode);
                return (values, e.Values);
            }));
        }

        /// <summary>
        /// 商品台帳の取り込みファイルを書く (弥生販売の「インポート → 商品台帳」に渡すもの)。結果の <see cref="YayoiHanbaiWriteResult.LineCount"/> は商品の数。
        /// 取り込みで必須の列が空ならエラー。ファイルの中のコードの重複はエラー。
        /// </summary>
        /// <param name="products">商品 (この順に書く)。</param>
        /// <param name="layout">レイアウト (既定は弥生販売 27)。商品を書けないレイアウトは例外。</param>
        public static YayoiHanbaiWriteResult WriteProducts(IEnumerable<YayoiHanbaiProductEntry> products, YayoiHanbaiLayout? layout = null)
        {
            ArgumentNullException.ThrowIfNull(products);
            layout ??= YayoiHanbaiLayout.Hanbai27;
            var recordLayout = WritableLayout(layout, YayoiHanbaiRecordKind.Product, "products");
            return WriteLedger(layout, recordLayout, HanbaiKeys.ProductCode, ProductKeys, products.Select(e =>
            {
                ArgumentNullException.ThrowIfNull(e, nameof(products));
                var values = new Dictionary<string, string>(StringComparer.Ordinal) { [HanbaiKeys.ProductCode] = e.Code ?? "" };
                SetOptional(values, HanbaiKeys.ProductName, e.Name);
                SetOptional(values, HanbaiKeys.ProductKana, e.Kana);
                SetOptional(values, HanbaiKeys.ModelNumber, e.ModelNumber);
                SetOptional(values, HanbaiKeys.Unit, e.Unit);
                if (e.TaxCategory is { } taxCategory) values[HanbaiKeys.TaxCategory] = Int(taxCategory);
                return (values, e.Values);
            }));
        }

        static YayoiHanbaiWriteResult WriteLedger(YayoiHanbaiLayout layout, YayoiHanbaiRecordLayout recordLayout, string codeKey, HashSet<string> managedKeys,
            IEnumerable<(Dictionary<string, string> Fixed, IReadOnlyDictionary<string, string>? Extra)> rows)
        {
            var errors = new List<YayoiFileError>();
            var lines = new List<string>();
            var codes = new Dictionary<string, int>(StringComparer.Ordinal);
            var rowIndex = -1;
            foreach (var (fixedValues, extra) in rows)
            {
                rowIndex++;
                var index = rowIndex;
                var outputLine = lines.Count + 1;
                YayoiFileError RowError(YayoiFileErrorKind kind, string message, string? key = null)
                {
                    var column = key == null ? null : recordLayout.FindColumn(key);
                    return new(kind, message) { SourceIndex = index, LineNumber = outputLine, ColumnNumber = column?.Number, ColumnName = column?.Name };
                }

                var values = new Dictionary<string, string>(fixedValues, StringComparer.Ordinal);
                AddExtraValues(values, extra, recordLayout, managedKeys, new HashSet<string>(), errors, e => RowError(YayoiFileErrorKind.InvalidValue, e));
                var code = values[codeKey];
                if (code.Length != 0)
                {
                    if (codes.TryGetValue(code, out var first)) errors.Add(RowError(YayoiFileErrorKind.DuplicateCode, $"The code is the same as the row at index {first}.", codeKey));
                    else codes[code] = index;
                }
                foreach (var key in values.Keys.Where(e => recordLayout.FindColumn(e) == null))
                {
                    errors.Add(RowError(YayoiFileErrorKind.InvalidValue, $"The layout '{layout.Name}' has no column '{key}'."));
                }
                var fields = new List<string>(recordLayout.Columns.Count);
                foreach (var column in recordLayout.Columns)
                {
                    var value = column.Key != null && !column.ExportOnly && values.TryGetValue(column.Key, out var v) ? v : "";
                    CheckValue(column, value, errors, RowError);
                    fields.Add(CsvBytes.Escape(value));
                }
                lines.Add(string.Join(",", fields));
            }
            return Result(lines, errors, 0, 0m);
        }

        // ---------------------------------------------------------------- 共通

        static YayoiHanbaiWriteResult Result(List<string> lines, List<YayoiFileError> errors, int slipCount, decimal total)
        {
            if (errors.Count != 0) return new YayoiHanbaiWriteResult(null, errors, slipCount, lines.Count, total);
            var text = new StringBuilder();
            foreach (var line in lines) text.Append(line).Append("\r\n");
            return new YayoiHanbaiWriteResult(FileText.ShiftJis.GetBytes(text.ToString()), errors, slipCount, lines.Count, total);
        }

        static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

        static void SetOptional(Dictionary<string, string> values, string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) values[key] = value;
        }

        static void SetDecimal(Dictionary<string, string> values, string key, decimal? value, int maxDecimalPlaces,
            List<YayoiFileError> errors, Func<YayoiFileErrorKind, string, string?, YayoiFileError> error)
        {
            if (value == null) return;
            if (HanbaiValues.Scale(value.Value) > maxDecimalPlaces)
            {
                errors.Add(error(YayoiFileErrorKind.InvalidNumber,
                    maxDecimalPlaces == 0 ? "The value must be an integer." : $"The value can have at most {maxDecimalPlaces} decimal places.", key));
            }
            values[key] = HanbaiValues.FormatNumber(value.Value);
        }

        static void AddExtraValues(Dictionary<string, string> values, IReadOnlyDictionary<string, string>? extra, YayoiHanbaiRecordLayout layout,
            HashSet<string> managedKeys, HashSet<string> importBlankKeys, List<YayoiFileError> errors, Func<string, YayoiFileError> error)
        {
            if (extra == null) return;
            foreach (var (key, value) in extra)
            {
                var column = layout.FindColumn(key);
                if (column == null) errors.Add(error($"The layout has no column '{key}'."));
                else if (managedKeys.Contains(key)) errors.Add(error($"The column '{key}' is set by a property, not by Values."));
                else if (column.ExportOnly) errors.Add(error($"The column '{key}' is export only."));
                else if (importBlankKeys.Contains(key) && !string.IsNullOrEmpty(value)) errors.Add(error($"The column '{key}' must be empty on import."));
                else if (!string.IsNullOrEmpty(value)) values[key] = value;
            }
        }

        //列の値の検査 (必須・文字・桁・数字・日付)
        static void CheckValue(YayoiHanbaiColumn column, string value, List<YayoiFileError> errors,
            Func<YayoiFileErrorKind, string, string?, YayoiFileError> error)
        {
            if (column.ValueType == YayoiHanbaiValueType.Blank) return;
            if (value.Length == 0)
            {
                if (column.Required && !column.ExportOnly) errors.Add(error(YayoiFileErrorKind.RequiredMissing, "The required column is empty.", column.Key));
                return;
            }
            switch (column.ValueType)
            {
                case YayoiHanbaiValueType.Text:
                    var forbidden = FileText.FindForbiddenChar(value, allowLineBreaks: false);
                    if (forbidden != null)
                    {
                        errors.Add(error(YayoiFileErrorKind.UnrepresentableCharacter, $"The value has a control (including line breaks) or private use character at position {forbidden + 1}.", column.Key));
                        return;
                    }
                    var unencodable = FileText.FindUnencodableChar(value, FileText.ShiftJis);
                    if (unencodable != null)
                    {
                        errors.Add(error(YayoiFileErrorKind.UnrepresentableCharacter, $"The character at position {unencodable + 1} cannot be written in Shift-JIS (CP932).", column.Key));
                        return;
                    }
                    var bytes = FileText.ShiftJis.GetByteCount(value);
                    if (column.MaxLength != null && bytes > column.MaxLength)
                    {
                        errors.Add(error(YayoiFileErrorKind.TooLong, $"The value is {bytes} bytes in Shift-JIS, but the column allows {column.MaxLength} (half-width digits).", column.Key));
                    }
                    break;
                case YayoiHanbaiValueType.Number:
                    if (!HanbaiValues.IsNumber(value))
                    {
                        errors.Add(error(YayoiFileErrorKind.InvalidNumber, "The value is not a number (half-width digits with an optional sign and decimal point).", column.Key));
                    }
                    else if (column.MaxLength != null && HanbaiValues.CountDigits(value) > column.MaxLength)
                    {
                        errors.Add(error(YayoiFileErrorKind.TooLong, $"The number has more than {column.MaxLength} digits.", column.Key));
                    }
                    break;
                case YayoiHanbaiValueType.Date:
                    if (value.Length != 8 || !HanbaiValues.TryParseDate(value, out var date) || date == null)
                    {
                        errors.Add(error(YayoiFileErrorKind.InvalidDate, "The date must be yyyymmdd.", column.Key));
                    }
                    break;
            }
        }
    }
}
