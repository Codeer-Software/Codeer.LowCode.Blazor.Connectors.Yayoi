using System.Globalization;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Hanbai
{
    /// <summary>弥生販売のファイルの値の読み書き (数字・日付)。</summary>
    static class HanbaiValues
    {
        static readonly Regex NumberPattern = new(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant);
        static readonly Regex DigitsPattern = new(@"^[0-9]+$", RegexOptions.CultureInvariant);

        /// <summary>半角の数字 (符号・小数点を含んでよい。桁区切り・空白・全角は不可)。</summary>
        public static bool IsNumber(string value) => NumberPattern.IsMatch(value);

        /// <summary>半角の数字だけ (符号・小数点なし)。</summary>
        public static bool IsDigits(string value) => DigitsPattern.IsMatch(value);

        /// <summary>整数か (符号は可・小数点は不可)。</summary>
        public static bool IsInteger(string value) => IsNumber(value) && !value.Contains('.');

        /// <summary>数字の桁数 (符号と小数点を除く)。</summary>
        public static int CountDigits(string number) => number.Count(char.IsAsciiDigit);

        public static decimal ParseDecimal(string value) => decimal.Parse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

        /// <summary>数字の文字が decimal に入るか (<see cref="IsNumber"/> を通っても、桁が多すぎると入らない)。</summary>
        public static bool FitsDecimal(string value) => decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

        /// <summary>明細の金額の合計 (空は 0)。decimal の範囲を超えたら false (例外にしない)。overflowIndex は超えた明細の位置。</summary>
        public static bool TrySum(IEnumerable<decimal?> amounts, out decimal total, out int overflowIndex)
        {
            total = 0m;
            overflowIndex = -1;
            var index = 0;
            foreach (var amount in amounts)
            {
                try
                {
                    total += amount ?? 0m;
                }
                catch (OverflowException)
                {
                    total = 0m;
                    overflowIndex = index;
                    return false;
                }
                index++;
            }
            return true;
        }

        /// <summary>合計 (範囲を超えたら 0。超えた読み込みはエラーにしてあるので、中身は返らない)。</summary>
        public static decimal SumOrZero(IEnumerable<decimal?> amounts) => TrySum(amounts, out var total, out _) ? total : 0m;

        public static int ParseInt(string value) => int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        public static decimal? ParseOptionalDecimal(string value) => value.Length == 0 ? null : ParseDecimal(value);

        public static int? ParseOptionalInt(string value) => value.Length == 0 ? null : ParseInt(value);

        /// <summary>数を書く (小数の末尾のゼロを付けない。指数表記にしない)。</summary>
        public static string FormatNumber(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

        /// <summary>小数の桁数 (末尾のゼロを除く)。</summary>
        public static int Scale(decimal value)
        {
            var text = FormatNumber(value);
            var dot = text.IndexOf('.');
            return dot < 0 ? 0 : text.Length - dot - 1;
        }

        /// <summary>日付を書く (西暦 8 桁 yyyymmdd)。</summary>
        public static string FormatDate(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        /// <summary>
        /// 日付を読む。空・全部ゼロは null (空の日付。全部ゼロを空とするのは推測・未確認)。
        /// 西暦 8 桁 (yyyymmdd) と和暦 6 桁 (eemmdd)。和暦の年 2 桁は項目一覧の規則で 21–31 を平成、それ以外を令和とみなす。
        /// 読めなければ false。
        /// </summary>
        public static bool TryParseDate(string value, out DateOnly? date)
        {
            date = null;
            if (value.Length == 0) return true;
            if (!IsDigits(value)) return false;
            if (value.All(e => e == '0')) return true;
            int year, month, day;
            if (value.Length == 8)
            {
                year = int.Parse(value[..4], CultureInfo.InvariantCulture);
                month = int.Parse(value[4..6], CultureInfo.InvariantCulture);
                day = int.Parse(value[6..], CultureInfo.InvariantCulture);
            }
            else if (value.Length == 6)
            {
                var era = int.Parse(value[..2], CultureInfo.InvariantCulture);
                if (era == 0) return false;
                year = 21 <= era && era <= 31 ? 1988 + era : 2018 + era;
                month = int.Parse(value[2..4], CultureInfo.InvariantCulture);
                day = int.Parse(value[4..], CultureInfo.InvariantCulture);
            }
            else
            {
                return false;
            }
            if (year < 1 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            date = new DateOnly(year, month, day);
            return true;
        }

        /// <summary>検査済みの日付の文字を読む。</summary>
        public static DateOnly? ParseDate(string value) => TryParseDate(value, out var date) ? date : throw new FormatException("Not a date.");
    }
}
