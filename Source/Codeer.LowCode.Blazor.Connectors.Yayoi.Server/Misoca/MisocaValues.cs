using Codeer.LowCode.Blazor.DataIO.Connectors;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca
{
    /// <summary>値の変換 (本体のパラメータ・Misoca の JSON・突き合わせの文字)。M365 の SharePointValues を Misoca の列の種類に合わせて写したもの。</summary>
    static class MisocaValues
    {
        static readonly Regex NumberText = new(@"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant);

        static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>数値を decimal にする。decimal に入らない値 (桁あふれ・NaN・無限大) は MisocaException。</summary>
        internal static decimal ToDecimal(object value)
        {
            try
            {
                return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is OverflowException or FormatException or InvalidCastException)
            {
                throw new MisocaException($"The value '{Convert.ToString(value, CultureInfo.InvariantCulture)}' is not a number that Misoca can store.", MisocaErrorKind.InvalidRequest, e);
            }
        }

        /// <summary>数値の文字 (末尾の 0 を落とす: 1.0 と 1 を同じにする)。指数表記にならない。</summary>
        internal static string FormatNumber(decimal value) => (value / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

        /// <summary>突き合わせ・Id に使う値の文字 (数値は末尾の 0 を落とす)。</summary>
        internal static string KeyText(object value)
        {
            switch (value)
            {
                case decimal d:
                    return FormatNumber(d);
                case sbyte or byte or short or ushort or int or uint or long or ulong or float or double:
                    return KeyText(ToDecimal(value));
                case DateOnly date:
                    return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                case DateTime dateTime:
                    return dateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
                case DateTimeOffset offset:
                    return KeyText(offset.UtcDateTime);
                case bool b:
                    return b ? "true" : "false";
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }

        static bool IsNumber(object value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;

        //UTC の時点にする (本体の約束: Kind が Local なら直し、Utc / Unspecified はそのまま UTC の時刻として扱う)
        static DateTime ToUtc(DateTime value)
            => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        /// <summary>
        /// 本体のパラメータの値を列の種類の比較用の値にする (整数・数 = decimal・日付 = その日の 0 時の DateTime・日時 = UTC の DateTime・真偽 = bool・文字 = string)。
        /// 列の種類で表せない値 (数の列に数でない文字など) は false。
        /// </summary>
        internal static bool TryConvert(MisocaColumnKind kind, object value, out object converted)
        {
            converted = value;
            switch (kind)
            {
                case MisocaColumnKind.Integer:
                case MisocaColumnKind.Decimal:
                    if (value is bool flag) { converted = flag ? 1m : 0m; return true; }
                    if (IsNumber(value))
                    {
                        try { converted = ToDecimal(value); return true; }
                        catch (MisocaException) { return false; }
                    }
                    if (value is string text && NumberText.IsMatch(text.Trim()) && decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    {
                        converted = number;
                        return true;
                    }
                    return false;
                case MisocaColumnKind.Date:
                    //暦の日 (時刻があれば、その日の 0 時からの時刻として比べる)
                    switch (value)
                    {
                        case DateOnly date: converted = date.ToDateTime(TimeOnly.MinValue); return true;
                        case DateTime dateTime: converted = DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified); return true;
                        case DateTimeOffset offset: converted = offset.DateTime; return true;
                        case string s when TryParseDate(s, out var d): converted = d.ToDateTime(TimeOnly.MinValue); return true;
                    }
                    return false;
                case MisocaColumnKind.DateTime:
                    switch (value)
                    {
                        case DateTime dateTime: converted = ToUtc(dateTime); return true;
                        case DateOnly date: converted = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc); return true;
                        case DateTimeOffset offset: converted = offset.UtcDateTime; return true;
                        case string s when TryParseInstant(s, out var parsed): converted = parsed; return true;
                    }
                    return false;
                case MisocaColumnKind.Bool:
                    switch (value)
                    {
                        case bool b: converted = b; return true;
                        case string s when s is "1" or "0" || bool.TryParse(s, out _): converted = s == "1" || (s != "0" && bool.Parse(s)); return true;
                    }
                    if (IsNumber(value))
                    {
                        var d = ToDecimal(value);
                        if (d is 0m or 1m) { converted = d == 1m; return true; }
                    }
                    return false;
                default:
                    converted = value switch
                    {
                        bool b => b ? "true" : "false",
                        _ when IsNumber(value) => FormatNumber(ToDecimal(value)),
                        DateOnly or DateTime or DateTimeOffset => KeyText(value),
                        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
                    };
                    return true;
            }
        }

        /// <summary>
        /// 結合の相手の列の種類の値にする (<see cref="TryConvert"/>)。文字にして比べる結合 (asText) では、文字を数にしたときに形が変わる値 ("01" → 1) は結ばない。
        /// </summary>
        internal static bool TryConvertJoinKey(MisocaColumnKind kind, object value, bool asText, out object converted)
        {
            if (!TryConvert(kind, value, out converted)) return false;
            var isNumber = kind is MisocaColumnKind.Integer or MisocaColumnKind.Decimal;
            return !asText || !isNumber || value is not string text || FormatNumber((decimal)converted) == text;
        }

        //時差つきの日時の文字 (2026-12-06T08:00:00+09:00 など) → UTC の DateTime。時差の無い文字は UTC として読む
        static bool TryParseInstant(string text, out DateTime value)
        {
            value = default;
            if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var offset)) return false;
            value = offset.UtcDateTime;
            return true;
        }

        //日付の文字 (yyyy-MM-dd・yyyy/MM/dd。後ろに時刻が続けば先頭の日付だけ)
        static bool TryParseDate(string text, out DateOnly value)
        {
            value = default;
            if (text.Length < 10) return false;
            var head = text[..10];
            if (text.Length != 10 && text[10] != 'T' && text[10] != ' ') return false;
            return DateOnly.TryParseExact(head, new[] { "yyyy-MM-dd", "yyyy/MM/dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        /// <summary>読んだ値を比較用の値にする (整数は decimal・日付は DateTime)。</summary>
        internal static object? ToComparable(object? value) => value switch
        {
            DateOnly date => date.ToDateTime(TimeOnly.MinValue),
            long or int or short => ToDecimal(value),
            _ => value,
        };

        /// <summary>比較用の値どうしの比較 (数値は数値・日時は日時・文字は序数・真偽は false &lt; true)。</summary>
        internal static int Compare(object a, object b)
        {
            a = ToComparable(a)!;
            b = ToComparable(b)!;
            if (a is decimal da && b is decimal db) return da.CompareTo(db);
            if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
            if (a.GetType() == b.GetType() && a is IComparable comparable) return comparable.CompareTo(b);
            return string.CompareOrdinal(KeyText(a), KeyText(b));
        }

        // ---------------------------------------------------------------- 読み出し

        //JSON の中の位置 (入れ子のオブジェクト)。途中が無ければ Undefined
        static JsonElement Find(JsonElement item, string[] path)
        {
            var current = item;
            foreach (var name in path)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out var next)) return default;
                current = next;
            }
            return current;
        }

        /// <summary>
        /// Misoca が返した値 → 列の種類の .NET の値。値が無い・null・文字の "" は null。
        /// 整数 = JSON の整数か整数の文字 / 数 = JSON の数か数の文字 / 日付 = yyyy-MM-dd (yyyy/MM/dd も読む) / 日時 = 時差つきの日時の文字 → UTC / 真偽 / JSON = 配列・オブジェクトの JSON の文字。
        /// 読めない値は MisocaException (別の値や文字のままにしない)。
        /// </summary>
        internal static object? ConvertResult(string table, MisocaColumnDefinition column, JsonElement element)
        {
            if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            var text = element.ValueKind == JsonValueKind.String ? element.GetString()! : null;
            if (text != null && text.Length == 0) return null;
            switch (column.Kind)
            {
                case MisocaColumnKind.String:
                    if (text != null) return text;
                    if (element.ValueKind == JsonValueKind.Number) return element.GetRawText();
                    if (element.ValueKind is JsonValueKind.True or JsonValueKind.False) return element.GetBoolean() ? "true" : "false";
                    break;
                case MisocaColumnKind.Integer:
                    if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var l)) return l;
                    if (text != null && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedLong)) return parsedLong;
                    break;
                case MisocaColumnKind.Decimal:
                    if (element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var d)) return d;
                    if (text != null && NumberText.IsMatch(text) && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) return parsed;
                    break;
                case MisocaColumnKind.Bool:
                    if (element.ValueKind is JsonValueKind.True or JsonValueKind.False) return element.GetBoolean();
                    if (text != null && bool.TryParse(text, out var b)) return b;
                    break;
                case MisocaColumnKind.Date:
                    if (text != null && TryParseDate(text, out var date)) return date;
                    break;
                case MisocaColumnKind.DateTime:
                    if (text != null && TryParseInstant(text, out var dateTime)) return dateTime;
                    break;
                case MisocaColumnKind.Json:
                    if (element.ValueKind is JsonValueKind.Array or JsonValueKind.Object) return JsonNode.Parse(element.GetRawText())!.ToJsonString(JsonOptions);
                    if (text != null) return text;
                    break;
            }
            var raw = text ?? element.GetRawText();
            if (100 < raw.Length) raw = raw[..100] + "...";
            var expected = column.Kind switch
            {
                MisocaColumnKind.Integer => "an integer",
                MisocaColumnKind.Decimal => "a number",
                MisocaColumnKind.Date => "a date",
                MisocaColumnKind.DateTime => "a date and time",
                MisocaColumnKind.Bool => "true or false",
                MisocaColumnKind.Json => "an array",
                _ => "text",
            };
            throw new MisocaException($"Misoca returned a value that cannot be read as {expected} (table '{table}', column '{column.Name}'): '{raw}'.", MisocaErrorKind.Unknown);
        }

        /// <summary>Misoca の 1 件 (JSON のオブジェクト) → 列名と .NET の値 (定義にある列だけ。無い項目は null)。ID が無ければ MisocaException。</summary>
        internal static Dictionary<string, object?> ToValues(MisocaTableDefinition definition, JsonElement item)
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var column in definition.Columns) values[column.Name] = ConvertResult(definition.Name, column, Find(item, column.Path));
            if (values[MisocaTableDefinition.KeyColumn] == null)
                throw new MisocaException($"Misoca returned a row without an id (table '{definition.Name}').", MisocaErrorKind.Unknown);
            return values;
        }

        /// <summary>
        /// 明細の 1 行 (親の items の要素) → 明細の表の列と値。行の ID は「親の ID:順番」、順番は 1 から。
        /// </summary>
        internal static Dictionary<string, object?> ToItemValues(MisocaTableDefinition definition, long parentId, int lineNumber, JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new MisocaException($"Misoca returned a line of '{definition.Parent!.Name}' that is not a JSON object (table '{definition.Name}').", MisocaErrorKind.Unknown);
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var column in definition.Columns) values[column.Name] = ConvertResult(definition.Name, column, Find(item, column.Path));
            values[MisocaTableDefinition.KeyColumn] = MisocaFilter.ItemId(parentId, lineNumber);
            values[definition.ParentIdColumn] = parentId;
            values[MisocaTableDefinition.LineNumberColumn] = (long)lineNumber;
            return values;
        }

        /// <summary>一覧に出る行か (ごみ箱・非表示でない)。<see cref="MisocaHiddenRule"/>。</summary>
        internal static bool IsVisible(MisocaTableDefinition definition, Dictionary<string, object?> row) => definition.HiddenRule switch
        {
            MisocaHiddenRule.TrashedAt => row.GetValueOrDefault("trashed_at") == null,
            MisocaHiddenRule.TrashedFlag => row.GetValueOrDefault("trashed") is not true,
            _ => true,
        };

        // ---------------------------------------------------------------- 書き込み

        static MisocaException CannotWrite(MisocaTableDefinition definition, MisocaColumnDefinition column, object value)
            => new($"The value '{Shorten(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)}' cannot be written to column '{column.Name}' of Misoca table '{definition.Name}' ({column.Kind}).", MisocaErrorKind.InvalidRequest);

        static string Shorten(string text) => text.Length <= 100 ? text : text[..100] + "...";

        /// <summary>書く値 → JSON。列の種類で表せない値は MisocaException。日付は yyyy-MM-dd、日時は UTC の yyyy-MM-ddTHH:mm:ssZ。</summary>
        internal static JsonNode ToJson(MisocaTableDefinition definition, MisocaColumnDefinition column, object value)
        {
            switch (column.Kind)
            {
                case MisocaColumnKind.Integer:
                    {
                        if (!TryConvert(column.Kind, value, out var converted)) throw CannotWrite(definition, column, value);
                        var d = (decimal)converted;
                        if (d != decimal.Truncate(d) || d < long.MinValue || long.MaxValue < d) throw CannotWrite(definition, column, value);
                        return JsonValue.Create((long)d);
                    }
                case MisocaColumnKind.Decimal:
                    {
                        if (!TryConvert(column.Kind, value, out var converted)) throw CannotWrite(definition, column, value);
                        return JsonValue.Create((decimal)converted);
                    }
                case MisocaColumnKind.Bool:
                    {
                        if (!TryConvert(column.Kind, value, out var converted)) throw CannotWrite(definition, column, value);
                        return JsonValue.Create((bool)converted);
                    }
                case MisocaColumnKind.Date:
                    {
                        if (!TryConvert(column.Kind, value, out var converted)) throw CannotWrite(definition, column, value);
                        var date = (DateTime)converted;
                        if (date.TimeOfDay != TimeSpan.Zero) throw CannotWrite(definition, column, value);
                        return JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    }
                case MisocaColumnKind.DateTime:
                    {
                        if (!TryConvert(column.Kind, value, out var converted)) throw CannotWrite(definition, column, value);
                        return JsonValue.Create(((DateTime)converted).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                    }
                case MisocaColumnKind.Json:
                    {
                        JsonNode? node = null;
                        if (value is string text)
                        {
                            try { node = JsonNode.Parse(text); }
                            catch (JsonException) { }
                        }
                        if (node is not JsonArray array) throw CannotWrite(definition, column, value);
                        //明細は、作成で送れる項目だけ送る (金額 price などの計算の値・行に足された別のキーは送らない)
                        if (column.Name == "items") return FilterItems(definition, column, array);
                        return array;
                    }
                default:
                    {
                        TryConvert(column.Kind, value, out var converted);
                        return JsonValue.Create((string)converted)!;
                    }
            }
        }

        static JsonArray FilterItems(MisocaTableDefinition definition, MisocaColumnDefinition column, JsonArray rows)
        {
            var result = new JsonArray();
            foreach (var row in rows)
            {
                if (row is not JsonObject source)
                    throw new MisocaException($"A row of column '{column.Name}' of Misoca table '{definition.Name}' is not a JSON object.", MisocaErrorKind.InvalidRequest);
                var item = new JsonObject();
                foreach (var key in definition.WritableItemKeys)
                {
                    if (source[key] is { } node) item[key] = node.DeepClone();
                }
                result.Add(item);
            }
            return result;
        }

        /// <summary>
        /// 作成 (POST) の本文。書ける列 (<see cref="MisocaColumnDefinition.IsWritable"/>) の値を、列の Path の位置 (入れ子のオブジェクト) に入れる。
        /// 読み取り専用の列 (ID・Misoca が決める値・計算の値) は値があっても送らずに黙って外す (レコードのコピーは、これらを表示しているフィールドの値も写して作成に乗せる)。
        /// 値が空 (null・長さ 0 の文字) の列は送らない (Misoca の既定になる)。表に無い列はエラー。
        /// </summary>
        internal static JsonObject CreateBody(MisocaTableDefinition definition, IEnumerable<ConnectorColumnValue> values)
        {
            var body = new JsonObject();
            foreach (var item in values)
            {
                var column = definition.FindColumn(item.ColumnName)
                    ?? throw new MisocaException($"Misoca table '{definition.Name}' has no column '{item.ColumnName}'.", MisocaErrorKind.InvalidRequest);
                var value = item.Value is DBNull ? null : item.Value;
                if (!column.IsWritable || value == null || value is string { Length: 0 }) continue;
                var parent = body;
                for (var i = 0; i < column.Path.Length - 1; i++)
                {
                    if (parent[column.Path[i]] is not JsonObject child)
                    {
                        child = new JsonObject();
                        parent[column.Path[i]] = child;
                    }
                    parent = child;
                }
                parent[column.Path[^1]] = ToJson(definition, column, value);
            }
            return body;
        }
    }
}
