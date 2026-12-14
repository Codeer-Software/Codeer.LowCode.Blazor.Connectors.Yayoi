using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.YayoiFiles
{
    /// <summary>
    /// 文字コードと文字の検査 (販売・会計で共用)。表せない文字を「?」に置き換えない (エンコーダ・デコーダの代替を例外にする)。
    /// </summary>
    static class FileText
    {
        /// <summary>Shift-JIS (Windows のコードページ 932)。読めない・書けない文字は例外 (代替の文字にしない)。</summary>
        public static Encoding ShiftJis { get; } = CreateShiftJis();

        /// <summary>UTF-8 (BOM を書かない)。読めない・書けない文字は例外。</summary>
        public static Encoding Utf8 { get; } = new UTF8Encoding(false, true);

        static Encoding CreateShiftJis()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        /// <summary>SHA-256 (小文字の 16 進)。</summary>
        public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        /// <summary>
        /// 値に入れてはいけない文字の位置 (0 から。文字単位) を返す。無ければ null。
        /// 制御文字 (改行・タブを含む。<paramref name="allowLineBreaks"/> なら CR・LF・タブだけは可)・私用領域 (外字・CP932 の 1 バイトの未定義の位置の写し) は不可。
        /// </summary>
        public static int? FindForbiddenChar(string value, bool allowLineBreaks)
        {
            var index = 0;
            foreach (var rune in value.EnumerateRunes())
            {
                var v = rune.Value;
                var isLineBreak = v == '\r' || v == '\n' || v == '\t';
                if ((Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control && !(allowLineBreaks && isLineBreak))
                    || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse)
                {
                    return index;
                }
                index++;
            }
            return null;
        }

        /// <summary>
        /// <paramref name="encoding"/> で書けない最初の文字の位置 (0 から。文字単位) を返す。全部書ければ null。
        /// </summary>
        public static int? FindUnencodableChar(string value, Encoding encoding)
        {
            try
            {
                encoding.GetByteCount(value);
                return null;
            }
            catch (EncoderFallbackException)
            {
            }
            var index = 0;
            foreach (var rune in value.EnumerateRunes())
            {
                try
                {
                    encoding.GetByteCount(rune.ToString());
                }
                catch (EncoderFallbackException)
                {
                    return index;
                }
                index++;
            }
            return 0;
        }

        /// <summary>文字の数 (サロゲートペアは 1 文字)。</summary>
        public static int CountChars(string value) => value.EnumerateRunes().Count();
    }

    /// <summary>CSV の 1 行 (読んだバイト列のまま)。</summary>
    sealed class CsvByteRow
    {
        /// <summary>行が始まるファイルの行 (1 から)。</summary>
        public int LineNumber { get; }

        /// <summary>列のバイト列 (引用符を外し、"" を " に戻したもの)。</summary>
        public IReadOnlyList<byte[]> Fields { get; }

        public CsvByteRow(int lineNumber, IReadOnlyList<byte[]> fields)
        {
            LineNumber = lineNumber;
            Fields = fields;
        }
    }

    /// <summary>
    /// CSV をバイトのまま行と列に分ける。区切り (,)・引用符 (")・改行 (CR・LF) は 1 バイトの ASCII で、
    /// Shift-JIS (CP932) の 2 バイト目 (0x40 以上) にも UTF-8 の多バイトの途中 (0x80 以上) にも現れないので、
    /// 文字コードを解く前に分けられる。解くのは列ごと (読めないバイトを行と列で伝えるため)。
    /// </summary>
    static class CsvBytes
    {
        const byte Quote = (byte)'"';
        const byte Comma = (byte)',';
        const byte Cr = (byte)'\r';
        const byte Lf = (byte)'\n';

        /// <summary>行に分ける。空の行 (何も無い行) は飛ばす。形が壊れた行はエラーにしてその行を返さない。</summary>
        public static List<CsvByteRow> Parse(byte[] data, List<YayoiFileError> errors)
        {
            var rows = new List<CsvByteRow>();
            var pos = 0;
            var line = 1;
            while (pos < data.Length)
            {
                var startLine = line;
                //空の行
                if (data[pos] == Cr || data[pos] == Lf)
                {
                    pos = SkipLineBreak(data, pos);
                    line++;
                    continue;
                }
                var fields = new List<byte[]>();
                string? error = null;
                while (true)
                {
                    var buffer = new List<byte>();
                    if (pos < data.Length && data[pos] == Quote)
                    {
                        pos++;
                        var closed = false;
                        while (pos < data.Length)
                        {
                            var b = data[pos];
                            if (b == Quote)
                            {
                                if (pos + 1 < data.Length && data[pos + 1] == Quote)
                                {
                                    buffer.Add(Quote);
                                    pos += 2;
                                    continue;
                                }
                                pos++;
                                closed = true;
                                break;
                            }
                            if (b == Lf) line++;
                            buffer.Add(b);
                            pos++;
                        }
                        if (!closed)
                        {
                            error = "A quoted field is not closed.";
                            break;
                        }
                        if (pos < data.Length && data[pos] != Comma && data[pos] != Cr && data[pos] != Lf)
                        {
                            error = "Unexpected characters after a closing quote.";
                            break;
                        }
                    }
                    else
                    {
                        while (pos < data.Length && data[pos] != Comma && data[pos] != Cr && data[pos] != Lf)
                        {
                            if (data[pos] == Quote)
                            {
                                error = "A quote appears inside an unquoted field.";
                                break;
                            }
                            buffer.Add(data[pos]);
                            pos++;
                        }
                        if (error != null) break;
                    }
                    fields.Add(buffer.ToArray());
                    if (pos < data.Length && data[pos] == Comma)
                    {
                        pos++;
                        continue;
                    }
                    break;
                }
                if (error != null)
                {
                    errors.Add(new YayoiFileError(YayoiFileErrorKind.InvalidCsv, error) { LineNumber = startLine });
                    //その行の残りを飛ばす (引用符が閉じていなければファイルの最後まで)
                    while (pos < data.Length && data[pos] != Cr && data[pos] != Lf) pos++;
                }
                else
                {
                    rows.Add(new CsvByteRow(startLine, fields));
                }
                if (pos < data.Length)
                {
                    pos = SkipLineBreak(data, pos);
                    line++;
                }
            }
            return rows;
        }

        static int SkipLineBreak(byte[] data, int pos)
        {
            if (data[pos] == Cr && pos + 1 < data.Length && data[pos + 1] == Lf) return pos + 2;
            return pos + 1;
        }

        /// <summary>UTF-8 の BOM で始まるか。</summary>
        public static bool StartsWithUtf8Bom(byte[] data) => data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;

        /// <summary>
        /// 書く値を CSV の列にする。区切り・引用符を含むときだけ引用符で囲む ("" に重ねる)。
        /// 改行は呼ぶ側が先に不可にしている。
        /// </summary>
        public static string Escape(string value)
            => value.IndexOfAny([',', '"']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
