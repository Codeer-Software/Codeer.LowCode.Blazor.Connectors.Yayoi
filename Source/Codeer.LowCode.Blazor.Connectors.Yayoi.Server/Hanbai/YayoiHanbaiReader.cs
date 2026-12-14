using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.YayoiFiles;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>弥生販売のファイルを読むときの設定。</summary>
    public sealed class YayoiHanbaiReadOptions
    {
        /// <summary>
        /// 先頭で飛ばす行の数 (弥生販売の出力の設定でタイトル・項目名の行を付けたとき)。既定は 0。
        /// 出力の既定にこの行があるかは実物で未確認。
        /// </summary>
        public int HeaderRowCount { get; init; }
    }

    /// <summary>
    /// 弥生販売が出力したファイル (得意先台帳・商品台帳・受注明細・売上明細) を読んで検査する。
    /// 文字コードは Shift-JIS (CP932)・区切りはカンマ。エラーが 1 つでもあれば行は返さない (<see cref="YayoiReadResult{TContent}.Content"/> は null)。
    /// DB への保存・取り込みの状態の管理はしない (ホストの仕事)。
    /// </summary>
    public static class YayoiHanbaiReader
    {
        /// <summary>得意先台帳を読む。</summary>
        public static YayoiReadResult<YayoiHanbaiCustomerFile> ReadCustomers(byte[] content, YayoiHanbaiLayout? layout = null, YayoiHanbaiReadOptions? options = null)
        {
            var records = Read(content, YayoiHanbaiRecordKind.Customer, layout, options, out var errors, out var hash, out var count);
            var rows = records.Select(e => new YayoiHanbaiCustomer(e.LineNumber, e.Values)).ToList();
            return new(new YayoiHanbaiCustomerFile(rows), errors, hash, count);
        }

        /// <summary>商品台帳を読む。</summary>
        public static YayoiReadResult<YayoiHanbaiProductFile> ReadProducts(byte[] content, YayoiHanbaiLayout? layout = null, YayoiHanbaiReadOptions? options = null)
        {
            var records = Read(content, YayoiHanbaiRecordKind.Product, layout, options, out var errors, out var hash, out var count);
            var rows = records.Select(e => new YayoiHanbaiProduct(e.LineNumber, e.Values)).ToList();
            return new(new YayoiHanbaiProductFile(rows), errors, hash, count);
        }

        /// <summary>
        /// 受注の明細 (受注明細表・受注入力リストの出力) を読む。伝票番号で伝票に束ねる。
        /// 同じ伝票の行は続いて並び、行番号は 1 から連番でなければならない (伝票ごとに並んでいない出力 (商品別など) はエラーになる)。
        /// </summary>
        public static YayoiReadResult<YayoiHanbaiOrderFile> ReadOrderLines(byte[] content, YayoiHanbaiLayout? layout = null, YayoiHanbaiReadOptions? options = null)
        {
            var records = Read(content, YayoiHanbaiRecordKind.OrderLine, layout, options, out var errors, out var hash, out var count);
            var lines = records.Select(e => new YayoiHanbaiSlipLine(YayoiHanbaiRecordKind.OrderLine, e.LineNumber, e.Values)).ToList();
            var slips = errors.Count == 0 ? GroupOrders(lines, errors) : [];
            CheckTotals(lines, slips, YayoiHanbaiRecordKind.OrderLine, layout, errors);
            return new(new YayoiHanbaiOrderFile(lines, slips), errors, hash, count);
        }

        /// <summary>
        /// 売上の明細 (売上明細表・売上入力リストの出力) を読む。売上は同じ番号の別の伝票があり得るので番号では束ねず、
        /// 行番号が 1 に戻る所で伝票を分ける (分けられなければ <see cref="YayoiHanbaiSalesFile.Slips"/> は null)。
        /// </summary>
        public static YayoiReadResult<YayoiHanbaiSalesFile> ReadSalesLines(byte[] content, YayoiHanbaiLayout? layout = null, YayoiHanbaiReadOptions? options = null)
        {
            var records = Read(content, YayoiHanbaiRecordKind.SalesLine, layout, options, out var errors, out var hash, out var count);
            var lines = records.Select(e => new YayoiHanbaiSlipLine(YayoiHanbaiRecordKind.SalesLine, e.LineNumber, e.Values)).ToList();
            var slips = errors.Count == 0 ? GroupSales(lines, errors) : null;
            CheckTotals(lines, slips, YayoiHanbaiRecordKind.SalesLine, layout, errors);
            return new(new YayoiHanbaiSalesFile(lines, slips), errors, hash, count);
        }

        sealed record Record(int LineNumber, IReadOnlyDictionary<string, string> Values);

        //整数で読むキー (区分・行番号)
        static readonly string[] IntegerKeys =
        [
            HanbaiKeys.DeleteMark, HanbaiKeys.SlipType, HanbaiKeys.LineNo, HanbaiKeys.LineType,
            HanbaiKeys.TradeType, HanbaiKeys.TaxTransfer, HanbaiKeys.TaxCategory,
        ];

        static List<Record> Read(byte[] content, YayoiHanbaiRecordKind kind, YayoiHanbaiLayout? layout, YayoiHanbaiReadOptions? options,
            out List<YayoiFileError> errors, out string hash, out int recordCount)
        {
            ArgumentNullException.ThrowIfNull(content);
            var recordLayout = (layout ?? YayoiHanbaiLayout.Hanbai27).Find(kind)
                ?? throw new NotSupportedException($"The layout '{(layout ?? YayoiHanbaiLayout.Hanbai27).Name}' has no definition for {kind}.");
            if (!recordLayout.CanRead) throw new NotSupportedException($"The layout '{(layout ?? YayoiHanbaiLayout.Hanbai27).Name}' cannot read {kind} (Yayoi does not export it).");
            var headerRowCount = options?.HeaderRowCount ?? 0;
            if (headerRowCount < 0) throw new ArgumentOutOfRangeException(nameof(options), "HeaderRowCount must not be negative.");

            errors = [];
            hash = FileText.Hash(content);
            recordCount = 0;
            var result = new List<Record>();
            if (CsvBytes.StartsWithUtf8Bom(content))
            {
                errors.Add(new YayoiFileError(YayoiFileErrorKind.InvalidEncoding, "The file starts with a UTF-8 byte order mark. Yayoi Hanbai files are Shift-JIS (CP932).") { LineNumber = 1 });
                return result;
            }

            var rows = CsvBytes.Parse(content, errors);
            recordCount = Math.Max(0, rows.Count - headerRowCount) + errors.Count;
            var requiredKeys = HanbaiKeys.RequiredOnRead(kind).ToHashSet(StringComparer.Ordinal);
            foreach (var row in rows.Skip(headerRowCount))
            {
                var values = ReadRow(row, recordLayout, requiredKeys, errors);
                if (values != null) result.Add(new Record(row.LineNumber, values));
            }
            return result;
        }

        //1 行を読む。エラーがあれば null
        static Dictionary<string, string>? ReadRow(CsvByteRow row, YayoiHanbaiRecordLayout layout, HashSet<string> requiredKeys, List<YayoiFileError> errors)
        {
            if (row.Fields.Count != layout.Columns.Count)
            {
                errors.Add(new YayoiFileError(YayoiFileErrorKind.ColumnCountMismatch,
                    $"The row has {row.Fields.Count} columns, but {layout.Title} has {layout.Columns.Count}.") { LineNumber = row.LineNumber });
                return null;
            }
            var errorCount = errors.Count;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < layout.Columns.Count; i++)
            {
                var column = layout.Columns[i];
                if (column.ValueType == YayoiHanbaiValueType.Blank) continue;
                YayoiFileError Error(YayoiFileErrorKind errorKind, string message)
                    => new(errorKind, message) { LineNumber = row.LineNumber, ColumnNumber = column.Number, ColumnName = column.Name };

                string text;
                try
                {
                    text = FileText.ShiftJis.GetString(row.Fields[i]);
                }
                catch (DecoderFallbackException)
                {
                    errors.Add(Error(YayoiFileErrorKind.InvalidEncoding, "The column has bytes that are not valid Shift-JIS (CP932)."));
                    continue;
                }
                var forbidden = FileText.FindForbiddenChar(text, allowLineBreaks: true);
                if (forbidden != null)
                {
                    errors.Add(Error(YayoiFileErrorKind.UnrepresentableCharacter, $"The column has a control or user-defined (private use) character at position {forbidden + 1}."));
                    continue;
                }
                values[column.Key!] = text;

                if (text.Length == 0)
                {
                    if (requiredKeys.Contains(column.Key!)) errors.Add(Error(YayoiFileErrorKind.RequiredMissing, "The required column is empty."));
                    continue;
                }
                switch (column.ValueType)
                {
                    case YayoiHanbaiValueType.Number:
                        if (!HanbaiValues.IsNumber(text))
                        {
                            errors.Add(Error(YayoiFileErrorKind.InvalidNumber, "The column is not a number (half-width digits with an optional sign and decimal point)."));
                        }
                        else if (!HanbaiValues.FitsDecimal(text))
                        {
                            errors.Add(Error(YayoiFileErrorKind.InvalidNumber, "The number has too many digits."));
                        }
                        else if (column.Key == HanbaiKeys.SlipNumber && !HanbaiValues.IsDigits(text))
                        {
                            errors.Add(Error(YayoiFileErrorKind.InvalidNumber, "The slip number must be digits only."));
                        }
                        else if (IntegerKeys.Contains(column.Key) && (!HanbaiValues.IsInteger(text) || HanbaiValues.CountDigits(text) > 9))
                        {
                            errors.Add(Error(YayoiFileErrorKind.InvalidNumber, "The column must be an integer."));
                        }
                        break;
                    case YayoiHanbaiValueType.Date:
                        if (!HanbaiValues.TryParseDate(text, out var date))
                        {
                            errors.Add(Error(YayoiFileErrorKind.InvalidDate, "The column is not a date (yyyymmdd or eemmdd)."));
                        }
                        else if (date == null && requiredKeys.Contains(column.Key!))
                        {
                            errors.Add(Error(YayoiFileErrorKind.RequiredMissing, "The required date is empty."));
                        }
                        break;
                }
            }
            if (errors.Count == errorCount && layout.IsSlip) CheckSlipLine(row, layout, values, errors);
            return errors.Count == errorCount ? values : null;
        }

        //伝票の明細の行の検査 (伝票区分・明細区分・行番号の範囲・商品コード)
        static void CheckSlipLine(CsvByteRow row, YayoiHanbaiRecordLayout layout, Dictionary<string, string> values, List<YayoiFileError> errors)
        {
            YayoiFileError Error(string key, YayoiFileErrorKind errorKind, string message)
            {
                var column = layout.FindColumn(key)!;
                return new(errorKind, message) { LineNumber = row.LineNumber, ColumnNumber = column.Number, ColumnName = column.Name };
            }
            var slipType = HanbaiValues.ParseInt(values[HanbaiKeys.SlipType]);
            if (slipType != layout.SlipTypeCode)
            {
                errors.Add(Error(HanbaiKeys.SlipType, YayoiFileErrorKind.UnknownSlipType, $"The slip type is not {layout.SlipTypeCode} ({layout.Title})."));
            }
            var lineType = HanbaiValues.ParseInt(values[HanbaiKeys.LineType]);
            if (!layout.LineTypeCodes.Contains(lineType))
            {
                errors.Add(Error(HanbaiKeys.LineType, YayoiFileErrorKind.UnknownLineType, $"The line type is not one of {string.Join(", ", layout.LineTypeCodes)}."));
            }
            var lineNo = HanbaiValues.ParseInt(values[HanbaiKeys.LineNo]);
            if (lineNo < 1 || lineNo > 100)
            {
                errors.Add(Error(HanbaiKeys.LineNo, YayoiFileErrorKind.InvalidValue, "The line number must be from 1 to 100."));
            }
            if (HanbaiKeys.ProductLineTypes.Contains(lineType) && values[HanbaiKeys.ProductCode].Length == 0)
            {
                errors.Add(Error(HanbaiKeys.ProductCode, YayoiFileErrorKind.RequiredMissing, "The product code is empty on a product line."));
            }
        }

        //金額の合計 (ファイル全体・伝票ごと) が数の範囲に入るか。入らなければ、超えた明細の行の金額の列のエラー (合計は例外にしない)
        static void CheckTotals(List<YayoiHanbaiSlipLine> lines, IReadOnlyList<YayoiHanbaiSlip>? slips, YayoiHanbaiRecordKind kind, YayoiHanbaiLayout? layout, List<YayoiFileError> errors)
        {
            var column = (layout ?? YayoiHanbaiLayout.Hanbai27).Find(kind)!.FindColumn(HanbaiKeys.Amount);
            void Check(IReadOnlyList<YayoiHanbaiSlipLine> target)
            {
                if (HanbaiValues.TrySum(target.Select(e => e.Amount), out _, out var index)) return;
                errors.Add(new YayoiFileError(YayoiFileErrorKind.InvalidNumber, "The total of the amounts is too large.")
                    { LineNumber = target[index].LineNumber, ColumnNumber = column?.Number, ColumnName = column?.Name });
            }
            var count = errors.Count;
            Check(lines);
            if (errors.Count != count) return;
            foreach (var slip in slips ?? []) Check(slip.Lines);
        }

        static YayoiFileError LineError(YayoiHanbaiSlipLine line, YayoiFileErrorKind kind, string message)
            => new(kind, message) { LineNumber = line.LineNumber };

        //同じ伝票の行に食い違いが無いか (番号・日付・得意先)
        static bool SameSlip(YayoiHanbaiSlipLine a, YayoiHanbaiSlipLine b)
            => a.SlipNumber == b.SlipNumber && a.SlipDate == b.SlipDate && a.CustomerCode == b.CustomerCode;

        //受注: 伝票番号で束ねる (同じ番号の行は続いて並び、行番号は 1 から連番)
        static List<YayoiHanbaiSlip> GroupOrders(List<YayoiHanbaiSlipLine> lines, List<YayoiFileError> errors)
        {
            var slips = new List<List<YayoiHanbaiSlipLine>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            List<YayoiHanbaiSlipLine>? current = null;
            var currentNumber = "";
            foreach (var line in lines)
            {
                //番号は数なので、先頭のゼロの有無は同じ番号として比べる
                var number = line.SlipNumber.TrimStart('0');
                if (current != null && number == currentNumber)
                {
                    var previous = current[^1];
                    if (line.LineNo != previous.LineNo + 1)
                    {
                        errors.Add(LineError(line, YayoiFileErrorKind.LineNumberGap, $"The line number should be {previous.LineNo + 1} (the lines of an order must be numbered from 1 without gaps)."));
                    }
                    if (!SameSlip(line, current[0]))
                    {
                        errors.Add(LineError(line, YayoiFileErrorKind.InconsistentSlip, "The slip date or customer differs from the first line of the same order."));
                    }
                    current.Add(line);
                    continue;
                }
                if (!seen.Add(number))
                {
                    errors.Add(LineError(line, YayoiFileErrorKind.DuplicateSlipNumber, "The order number appears again after other orders (the lines of an order must be consecutive, and order numbers are unique)."));
                }
                if (line.LineNo != 1)
                {
                    errors.Add(LineError(line, YayoiFileErrorKind.LineNumberGap, "The first line of an order must have line number 1."));
                }
                current = [line];
                currentNumber = number;
                slips.Add(current);
            }
            return errors.Count == 0 ? slips.Select(e => new YayoiHanbaiSlip(e)).ToList() : [];
        }

        //売上: 行番号が 1 に戻る所で分ける。分けた中で伝票の項目が食い違えば束ねない (null)
        static List<YayoiHanbaiSlip>? GroupSales(List<YayoiHanbaiSlipLine> lines, List<YayoiFileError> errors)
        {
            var slips = new List<List<YayoiHanbaiSlipLine>>();
            var determinable = true;
            List<YayoiHanbaiSlipLine>? current = null;
            foreach (var line in lines)
            {
                if (line.LineNo == 1)
                {
                    current = [line];
                    slips.Add(current);
                    continue;
                }
                if (current == null || line.LineNo != current[^1].LineNo + 1)
                {
                    errors.Add(LineError(line, YayoiFileErrorKind.LineNumberGap,
                        current == null ? "The first line must have line number 1." : $"The line number should be 1 or {current[^1].LineNo + 1}."));
                    //続く行はこの行からの連番として見る (飛びを 1 か所で 1 回だけ伝える)
                    if (current == null)
                    {
                        current = [];
                        slips.Add(current);
                    }
                    current.Add(line);
                    continue;
                }
                if (!SameSlip(line, current[0])) determinable = false;
                current.Add(line);
            }
            if (errors.Count != 0 || !determinable) return null;
            return slips.Select(e => new YayoiHanbaiSlip(e)).ToList();
        }
    }
}
