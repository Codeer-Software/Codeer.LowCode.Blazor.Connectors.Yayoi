using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;

namespace LowCodeApp.Server.Yayoi
{
    /// <summary>弥生販売・弥生会計 Next のファイルの検査のエラーを、利用者向けの文言 (行・列・理由) にする。原文 (英語の Message) は使わない。</summary>
    static class YayoiErrorText
    {
        /// <summary>エラーを 1 行ずつの文言にする (多すぎるときは先頭だけ)。</summary>
        public static string ToText(IEnumerable<YayoiFileError> errors, int max = 50)
        {
            var list = errors.ToList();
            var lines = list.Take(max).Select(ToText).ToList();
            if (list.Count > max) lines.Add($"ほか {list.Count - max} 件");
            return string.Join(Environment.NewLine, lines);
        }

        public static string ToText(YayoiFileError error)
        {
            var position = new List<string>();
            if (error.FileIndex is { } file && file > 0) position.Add($"{file + 1} つ目のファイル");
            if (error.LineNumber is { } line) position.Add($"{line} 行目");
            if (error.ColumnNumber is { } column) position.Add($"{column} 列目" + (string.IsNullOrEmpty(error.ColumnName) ? string.Empty : $" ({error.ColumnName})"));
            var where = position.Count == 0 ? "ファイル全体" : string.Join(" ", position);
            return $"{where}: {Reason(error.Kind)}";
        }

        static string Reason(YayoiFileErrorKind kind) => kind switch
        {
            YayoiFileErrorKind.InvalidEncoding => "文字コードが Shift-JIS ではありません",
            YayoiFileErrorKind.UnrepresentableCharacter => "ファイルに書けない文字があります",
            YayoiFileErrorKind.InvalidCsv => "CSV の形が壊れています",
            YayoiFileErrorKind.ColumnCountMismatch => "列の数が違います",
            YayoiFileErrorKind.RequiredMissing => "必須の項目が空です",
            YayoiFileErrorKind.InvalidNumber => "数として読めません",
            YayoiFileErrorKind.InvalidDate => "日付として読めないか、範囲の外です",
            YayoiFileErrorKind.UnknownSlipType => "伝票区分が違います",
            YayoiFileErrorKind.UnknownLineType => "明細区分が違います",
            YayoiFileErrorKind.LineNumberGap => "行番号が 1 からの連番になっていません",
            YayoiFileErrorKind.InconsistentSlip => "同じ伝票の行で伝票の項目が食い違っています",
            YayoiFileErrorKind.DuplicateSlipNumber => "伝票番号が重複しています",
            YayoiFileErrorKind.TooLong => "長すぎます",
            YayoiFileErrorKind.InvalidValue => "値が決められた範囲の外です",
            YayoiFileErrorKind.TooManyLines => "明細の行が多すぎます",
            YayoiFileErrorKind.NoLines => "明細がありません",
            YayoiFileErrorKind.Unbalanced => "貸借が一致しません",
            YayoiFileErrorKind.TooLarge => "1 つの仕訳だけでファイルの上限を超えます",
            YayoiFileErrorKind.DuplicateCode => "コードが重複しています",
            _ => "内容に誤りがあります",
        };
    }
}
