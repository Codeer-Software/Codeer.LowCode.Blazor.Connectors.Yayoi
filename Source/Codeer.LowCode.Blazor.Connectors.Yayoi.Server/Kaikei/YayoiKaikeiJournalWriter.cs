using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Kaikei;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.YayoiFiles;
using System.Globalization;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>弥生会計 Next の仕訳のファイル 1 つ (分けたうちの 1 つ)。</summary>
    public sealed class YayoiKaikeiFile
    {
        /// <summary>ファイルのバイト列 (カンマ区切り・改行は CR LF・見出しの行なし)。</summary>
        public byte[] Content { get; }
        /// <summary><see cref="Content"/> の SHA-256 (小文字の 16 進)。</summary>
        public string ContentHash { get; }
        /// <summary>このファイルの最初の仕訳の、渡した仕訳の中の位置 (0 から)。</summary>
        public int FirstJournalIndex { get; }
        /// <summary>仕訳の数。</summary>
        public int JournalCount { get; }
        /// <summary>明細の行の数 (= ファイルの行の数)。</summary>
        public int LineCount { get; }
        /// <summary>借方の税込金額の合計。</summary>
        public long DebitTotal { get; }
        /// <summary>貸方の税込金額の合計 (仕訳ごとに貸借を検査しているので <see cref="DebitTotal"/> と同じ)。</summary>
        public long CreditTotal { get; }

        internal YayoiKaikeiFile(byte[] content, int firstJournalIndex, int journalCount, int lineCount, long debitTotal, long creditTotal)
        {
            Content = content;
            ContentHash = FileText.Hash(content);
            FirstJournalIndex = firstJournalIndex;
            JournalCount = journalCount;
            LineCount = lineCount;
            DebitTotal = debitTotal;
            CreditTotal = creditTotal;
        }
    }

    /// <summary>仕訳のファイルを書いた結果。エラーが 1 つでもあればファイルは作らない (<see cref="Files"/> は空)。</summary>
    public sealed class YayoiKaikeiWriteResult
    {
        /// <summary>ファイル (上限を超えるときは仕訳の境目で分けた複数)。エラーがあれば空。仕訳が 0 件でも空。</summary>
        public IReadOnlyList<YayoiKaikeiFile> Files { get; }
        /// <summary>エラーの一覧。空なら合格。</summary>
        public IReadOnlyList<YayoiFileError> Errors { get; }
        /// <summary>合格したか (エラーが無い)。</summary>
        public bool IsAccepted => Errors.Count == 0;
        /// <summary>仕訳の数。</summary>
        public int JournalCount { get; }
        /// <summary>明細の行の数。</summary>
        public int LineCount { get; }
        /// <summary>借方の税込金額の合計。</summary>
        public long DebitTotal { get; }
        /// <summary>貸方の税込金額の合計。</summary>
        public long CreditTotal { get; }

        internal YayoiKaikeiWriteResult(IReadOnlyList<YayoiKaikeiFile> files, IReadOnlyList<YayoiFileError> errors, int journalCount, int lineCount, long debitTotal, long creditTotal)
        {
            Errors = errors;
            Files = errors.Count == 0 ? files : [];
            JournalCount = journalCount;
            LineCount = lineCount;
            DebitTotal = debitTotal;
            CreditTotal = creditTotal;
        }
    }

    /// <summary>
    /// 弥生会計 Next の仕訳のインポートファイルを書く (設定 → インポート に渡すもの)。列の順は公式のページ「インポートデータの記述形式」の仕訳データの表のとおり。
    /// 検査: 貸借の一致・1 仕訳 100 行まで・必須の項目・長さの上限 (切り捨てずエラー)・金額の範囲・会計期間 (渡したとき)・書けない文字。
    /// 1 ファイル 5,000 行・500 MB を超えるときは仕訳の境目で複数のファイルに分ける。
    /// 科目・税区分の名前は検査しない (事業所ごとに違う)。弥生会計 Next が取り込んだかはこのライブラリには分からない。
    /// </summary>
    public static class YayoiKaikeiJournalWriter
    {
        const int MaxLinesPerJournal = 100;

        /// <summary>仕訳のファイルを書く。</summary>
        public static YayoiKaikeiWriteResult Write(IEnumerable<YayoiKaikeiJournal> journals, YayoiKaikeiWriteOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(journals);
            options ??= new YayoiKaikeiWriteOptions();
            if (options.MaxLinesPerFile < 1 || options.MaxLinesPerFile > YayoiKaikeiWriteOptions.OfficialMaxLinesPerFile)
                throw new ArgumentOutOfRangeException(nameof(options), $"MaxLinesPerFile must be from 1 to {YayoiKaikeiWriteOptions.OfficialMaxLinesPerFile}.");
            if (options.MaxBytesPerFile < 1 || options.MaxBytesPerFile > YayoiKaikeiWriteOptions.OfficialMaxBytesPerFile)
                throw new ArgumentOutOfRangeException(nameof(options), $"MaxBytesPerFile must be from 1 to {YayoiKaikeiWriteOptions.OfficialMaxBytesPerFile}.");
            if ((options.PeriodStart == null) != (options.PeriodEnd == null))
                throw new ArgumentException("PeriodStart and PeriodEnd must be given together.", nameof(options));
            if (options.PeriodStart > options.PeriodEnd)
                throw new ArgumentException("PeriodStart must not be after PeriodEnd.", nameof(options));

            var list = journals.ToList();
            var encoding = options.Encoding == YayoiKaikeiEncoding.ShiftJis ? FileText.ShiftJis : FileText.Utf8;
            var errors = new List<YayoiFileError>();
            for (var i = 0; i < list.Count; i++)
            {
                ArgumentNullException.ThrowIfNull(list[i], nameof(journals));
                Validate(list[i], i, options, encoding, errors);
            }
            var lineCount = list.Sum(e => e.Lines?.Count ?? 0);
            long debitTotal = 0, creditTotal = 0;
            if (errors.Count == 0)
            {
                debitTotal = list.Sum(e => e.Lines.Sum(l => l.Debit?.Amount ?? 0));
                creditTotal = list.Sum(e => e.Lines.Sum(l => l.Credit?.Amount ?? 0));
            }
            if (errors.Count != 0) return new YayoiKaikeiWriteResult([], errors, list.Count, lineCount, debitTotal, creditTotal);

            var columnCount = list.Any(e => e.Lines.Any(l => !string.IsNullOrEmpty(l.Debit?.PartnerName) || !string.IsNullOrEmpty(l.Credit?.PartnerName)))
                ? KaikeiColumns.All.Count : KaikeiColumns.ShortCount;
            var files = Pack(list, options, encoding, columnCount, errors);
            return new YayoiKaikeiWriteResult(files, errors, list.Count, lineCount, debitTotal, creditTotal);
        }

        //仕訳 1 つの検査
        static void Validate(YayoiKaikeiJournal journal, int index, YayoiKaikeiWriteOptions options, Encoding encoding, List<YayoiFileError> errors)
        {
            YayoiFileError JournalError(YayoiFileErrorKind kind, string message, int? column = null)
                => new(kind, message) { SourceIndex = index, ColumnNumber = column, ColumnName = column == null ? null : KaikeiColumns.Get(column.Value).Name };

            var lines = journal.Lines ?? [];
            if (lines.Count == 0)
            {
                errors.Add(JournalError(YayoiFileErrorKind.NoLines, "The journal has no lines."));
                return;
            }
            if (lines.Count > MaxLinesPerJournal)
            {
                errors.Add(JournalError(YayoiFileErrorKind.TooManyLines, $"The journal has {lines.Count} lines, but a journal can have at most {MaxLinesPerJournal}. Split it into smaller journals."));
                return;
            }
            if (options.PeriodStart != null && (journal.Date < options.PeriodStart || journal.Date > options.PeriodEnd))
            {
                errors.Add(JournalError(YayoiFileErrorKind.InvalidDate, "The date is outside the accounting period.", KaikeiColumns.Date));
            }
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                ArgumentNullException.ThrowIfNull(line, nameof(journal));
                var lineIndex = i;
                YayoiFileError LineError(YayoiFileErrorKind kind, string message, int? column = null)
                    => new(kind, message) { SourceIndex = index, SourceLineIndex = lineIndex, ColumnNumber = column, ColumnName = column == null ? null : KaikeiColumns.Get(column.Value).Name };

                if (lines.Count == 1)
                {
                    if (line.Debit == null) errors.Add(LineError(YayoiFileErrorKind.RequiredMissing, "A single-line journal needs both a debit and a credit.", KaikeiColumns.DebitAccount));
                    if (line.Credit == null) errors.Add(LineError(YayoiFileErrorKind.RequiredMissing, "A single-line journal needs both a debit and a credit.", KaikeiColumns.CreditAccount));
                }
                else if (line.Debit == null && line.Credit == null)
                {
                    errors.Add(LineError(YayoiFileErrorKind.RequiredMissing, "The line has neither a debit nor a credit."));
                }
                if (line.Debit != null) ValidateEntry(line.Debit, true, options, encoding, errors, LineError);
                if (line.Credit != null) ValidateEntry(line.Credit, false, options, encoding, errors, LineError);
                CheckText(line.Description, KaikeiColumns.Description, encoding, errors, LineError);
                CheckText(line.Memo, KaikeiColumns.Memo, encoding, errors, LineError);
                if (line.Sticky != null && (line.Sticky < 0 || line.Sticky > 5))
                {
                    errors.Add(LineError(YayoiFileErrorKind.InvalidValue, "The sticky note must be from 0 to 5.", KaikeiColumns.Sticky1));
                }
            }
            //金額が範囲の外の行があれば (エラーは上で足した) 貸借の合計は取らない (合計があふれることがある)
            static bool InRange(YayoiKaikeiEntry? entry) => entry == null || (KaikeiColumns.MinAmount <= entry.Amount && entry.Amount <= KaikeiColumns.MaxAmount);
            if (!lines.All(e => InRange(e.Debit) && InRange(e.Credit))) return;
            var debit = lines.Sum(e => e.Debit?.Amount ?? 0);
            var credit = lines.Sum(e => e.Credit?.Amount ?? 0);
            if (debit != credit)
            {
                errors.Add(JournalError(YayoiFileErrorKind.Unbalanced, "The debit total and the credit total differ."));
            }
        }

        static void ValidateEntry(YayoiKaikeiEntry entry, bool debit, YayoiKaikeiWriteOptions options, Encoding encoding, List<YayoiFileError> errors,
            Func<YayoiFileErrorKind, string, int?, YayoiFileError> error)
        {
            var account = debit ? KaikeiColumns.DebitAccount : KaikeiColumns.CreditAccount;
            var subAccount = debit ? KaikeiColumns.DebitSubAccount : KaikeiColumns.CreditSubAccount;
            var department = debit ? KaikeiColumns.DebitDepartment : KaikeiColumns.CreditDepartment;
            var taxCategory = debit ? KaikeiColumns.DebitTaxCategory : KaikeiColumns.CreditTaxCategory;
            var amount = debit ? KaikeiColumns.DebitAmount : KaikeiColumns.CreditAmount;
            var taxAmount = debit ? KaikeiColumns.DebitTaxAmount : KaikeiColumns.CreditTaxAmount;
            var partner = debit ? KaikeiColumns.DebitPartnerName : KaikeiColumns.CreditPartnerName;

            if (string.IsNullOrEmpty(entry.Account)) errors.Add(error(YayoiFileErrorKind.RequiredMissing, "The account is empty.", account));
            else CheckText(entry.Account, account, encoding, errors, error);
            if (CheckText(entry.SubAccount, subAccount, encoding, errors, error)
                && entry.Account != null && KaikeiColumns.PartnerSubAccountAccounts.Contains(entry.Account)
                && FileText.CountChars(entry.SubAccount!) > KaikeiColumns.PartnerSubAccountMaxChars)
            {
                errors.Add(error(YayoiFileErrorKind.TooLong,
                    $"The sub-account of this account must be at most {KaikeiColumns.PartnerSubAccountMaxChars} characters (Yayoi truncates 22 or more).", subAccount));
            }
            CheckText(entry.Department, department, encoding, errors, error);
            if (string.IsNullOrEmpty(entry.TaxCategory)) errors.Add(error(YayoiFileErrorKind.RequiredMissing, "The tax category is empty.", taxCategory));
            else CheckText(entry.TaxCategory, taxCategory, encoding, errors, error);
            CheckAmount(entry.Amount, amount, errors, error);
            if (entry.TaxAmount != null) CheckAmount(entry.TaxAmount.Value, taxAmount, errors, error);
            else if (options.TaxMethod == YayoiKaikeiTaxMethod.Exclusive) errors.Add(error(YayoiFileErrorKind.RequiredMissing, "The tax amount is required for the tax-exclusive method.", taxAmount));
            CheckText(entry.PartnerName, partner, encoding, errors, error);
        }

        static void CheckAmount(long value, int column, List<YayoiFileError> errors, Func<YayoiFileErrorKind, string, int?, YayoiFileError> error)
        {
            if (value > KaikeiColumns.MaxAmount || value < KaikeiColumns.MinAmount)
            {
                errors.Add(error(YayoiFileErrorKind.InvalidNumber, "The amount must be at most 12 digits (11 digits when negative).", column));
            }
        }

        //文字の検査。値があり、問題が無ければ true
        static bool CheckText(string? value, int column, Encoding encoding, List<YayoiFileError> errors, Func<YayoiFileErrorKind, string, int?, YayoiFileError> error)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var forbidden = FileText.FindForbiddenChar(value, allowLineBreaks: false);
            if (forbidden != null)
            {
                errors.Add(error(YayoiFileErrorKind.UnrepresentableCharacter, $"The value has a control (including line breaks) or private use character at position {forbidden + 1}.", column));
                return false;
            }
            var unencodable = FileText.FindUnencodableChar(value, encoding);
            if (unencodable != null)
            {
                errors.Add(error(YayoiFileErrorKind.UnrepresentableCharacter, $"The character at position {unencodable + 1} cannot be written in {encoding.WebName}.", column));
                return false;
            }
            var max = KaikeiColumns.Get(column).MaxChars;
            var count = FileText.CountChars(value);
            if (max != null && count > max)
            {
                errors.Add(error(YayoiFileErrorKind.TooLong, $"The value is {count} characters, but the column allows {max}.", column));
                return false;
            }
            return true;
        }

        //仕訳を行にして、上限を超えないように仕訳の境目でファイルに分ける
        static List<YayoiKaikeiFile> Pack(List<YayoiKaikeiJournal> journals, YayoiKaikeiWriteOptions options, Encoding encoding, int columnCount, List<YayoiFileError> errors)
        {
            var preamble = options.Encoding == YayoiKaikeiEncoding.Utf8WithBom ? Encoding.UTF8.GetPreamble() : [];
            var files = new List<YayoiKaikeiFile>();
            var buffer = new MemoryStream();
            int first = 0, journalCount = 0, lineCount = 0;
            long debit = 0, credit = 0;

            void Flush()
            {
                if (journalCount == 0) return;
                files.Add(new YayoiKaikeiFile(buffer.ToArray(), first, journalCount, lineCount, debit, credit));
                buffer = new MemoryStream();
                journalCount = 0;
                lineCount = 0;
                debit = 0;
                credit = 0;
            }

            for (var i = 0; i < journals.Count; i++)
            {
                var journal = journals[i];
                var bytes = encoding.GetBytes(Render(journal, columnCount));
                if (journal.Lines.Count > options.MaxLinesPerFile || preamble.Length + bytes.Length > options.MaxBytesPerFile)
                {
                    errors.Add(new YayoiFileError(YayoiFileErrorKind.TooLarge, "The journal alone exceeds the limit of a file.") { SourceIndex = i });
                    continue;
                }
                if (journalCount != 0 && (lineCount + journal.Lines.Count > options.MaxLinesPerFile || buffer.Length + bytes.Length > options.MaxBytesPerFile))
                {
                    Flush();
                }
                if (journalCount == 0)
                {
                    first = i;
                    buffer.Write(preamble);
                }
                buffer.Write(bytes);
                journalCount++;
                lineCount += journal.Lines.Count;
                debit += journal.Lines.Sum(e => e.Debit?.Amount ?? 0);
                credit += journal.Lines.Sum(e => e.Credit?.Amount ?? 0);
            }
            Flush();
            return errors.Count == 0 ? files : [];
        }

        //仕訳 1 つの行 (末尾に CR LF)
        static string Render(YayoiKaikeiJournal journal, int columnCount)
        {
            var text = new StringBuilder();
            var count = journal.Lines.Count;
            for (var i = 0; i < count; i++)
            {
                var line = journal.Lines[i];
                var fields = new string[columnCount];
                Array.Fill(fields, "");
                fields[KaikeiColumns.Flag - 1] = count == 1 ? "2000" : i == 0 ? "2110" : i == count - 1 ? "2101" : "2100";
                fields[KaikeiColumns.Closing - 1] = journal.IsClosingEntry ? "本決" : "";
                fields[KaikeiColumns.Date - 1] = journal.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                SetEntry(fields, line.Debit, KaikeiColumns.DebitAccount, KaikeiColumns.DebitPartnerName, columnCount);
                SetEntry(fields, line.Credit, KaikeiColumns.CreditAccount, KaikeiColumns.CreditPartnerName, columnCount);
                fields[KaikeiColumns.Description - 1] = line.Description ?? "";
                fields[KaikeiColumns.Memo - 1] = line.Memo ?? "";
                fields[KaikeiColumns.Sticky1 - 1] = line.Sticky?.ToString(CultureInfo.InvariantCulture) ?? "";
                text.Append(string.Join(",", fields.Select(CsvBytes.Escape))).Append("\r\n");
            }
            return text.ToString();
        }

        //借方 (5–10 列) か貸方 (11–16 列)。無い側は勘定科目を空、税込金額を 0 にする (公式のページ: 勘定科目がない場合は「0」を入力)
        static void SetEntry(string[] fields, YayoiKaikeiEntry? entry, int accountColumn, int partnerColumn, int columnCount)
        {
            var i = accountColumn - 1;
            if (entry == null)
            {
                fields[i + 4] = "0";
                return;
            }
            fields[i] = entry.Account;
            fields[i + 1] = entry.SubAccount ?? "";
            fields[i + 2] = entry.Department ?? "";
            fields[i + 3] = entry.TaxCategory;
            fields[i + 4] = entry.Amount.ToString(CultureInfo.InvariantCulture);
            fields[i + 5] = entry.TaxAmount?.ToString(CultureInfo.InvariantCulture) ?? "";
            if (partnerColumn <= columnCount) fields[partnerColumn - 1] = entry.PartnerName ?? "";
        }
    }
}
