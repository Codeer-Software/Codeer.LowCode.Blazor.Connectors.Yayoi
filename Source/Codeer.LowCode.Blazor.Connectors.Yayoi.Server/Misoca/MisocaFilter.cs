namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca
{
    /// <summary>Misoca から行を読む方法。</summary>
    abstract record RowSource;
    /// <summary>一覧を全ページたどる。</summary>
    sealed record AllRows : RowSource;
    /// <summary>ID を指定して 1 件ずつ読む (GET {ItemPath}/{id})。明細の表では親の ID。</summary>
    sealed record RowsById(List<long> Ids) : RowSource;

    /// <summary>
    /// 条件の構文木 → Misoca から行を読む方法と、読んだ行のメモリでの評価。M365 の SharePointFilter の写し (任せる絞り込みを ID だけにしたもの)。
    /// Misoca に任せるのは「ID の一致」(and でつながる位置にある id = 値・値のどれか) だけで、1 件を取る API で読む。それ以外は一覧を全部読む。
    /// 明細の表では、親の ID の一致 (invoice_id など) と明細の ID の一致 ("親の ID:順番" の親の ID) で、その親だけを 1 件を取る API で読む。
    /// 一覧の絞り込み (日付・状態・キーワード) は実物で確かめていないので渡さない。読んだ行にはいつも条件の全体をメモリで評価する (3 値の論理)。
    /// </summary>
    static class MisocaFilter
    {
        /// <summary>ID を指定して読む数の上限 (超えたら一覧を全部読む)。</summary>
        internal const int MaxIdLookups = 20;

        /// <summary>条件に合う行を必ず含む読み方を決める。filter が null なら全部。</summary>
        internal static RowSource Plan(FilterNode? filter, MisocaTableDefinition definition)
        {
            if (filter == null) return new AllRows();
            var conjuncts = filter is AndNode and ? and.Children : new List<FilterNode> { filter };
            foreach (var conjunct in conjuncts)
            {
                if (definition.Parent == null)
                {
                    if (TryGetIds(conjunct, MisocaTableDefinition.KeyColumn, ToId, out var ids)) return new RowsById(ids);
                }
                else
                {
                    if (TryGetIds(conjunct, definition.ParentIdColumn, ToId, out var parentIds)) return new RowsById(parentIds);
                    if (TryGetIds(conjunct, MisocaTableDefinition.KeyColumn, ItemParentId, out var itemParentIds)) return new RowsById(itemParentIds);
                }
            }
            return new AllRows();
        }

        //ID として表せる値 (正の整数)。表せない値 (小数・0 以下・数でない文字) は null
        static long? ToId(object value)
        {
            if (!MisocaValues.TryConvert(MisocaColumnKind.Integer, value, out var converted)) return null;
            var number = (decimal)converted;
            if (number != decimal.Truncate(number) || number <= 0 || long.MaxValue < number) return null;
            return (long)number;
        }

        //明細の ID ("親の ID:順番") の親の ID。形が違えば null
        static long? ItemParentId(object value) => ParseItemId(value as string ?? MisocaValues.KeyText(value)) is { } id ? id.ParentId : null;

        /// <summary>明細の ID ("親の ID:順番"。どちらも正の整数・先頭のゼロなし) を分ける。形が違えば null。</summary>
        internal static (long ParentId, long LineNumber)? ParseItemId(string text)
        {
            var parts = text.Split(':');
            if (parts.Length != 2) return null;
            static long? Part(string s) => s.Length != 0 && s[0] != '0' && s.All(char.IsAsciiDigit) && long.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
            return Part(parts[0]) is { } parent && Part(parts[1]) is { } line ? (parent, line) : null;
        }

        /// <summary>明細の ID ("親の ID:順番")。</summary>
        internal static string ItemId(long parentId, long lineNumber)
            => parentId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + lineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);

        //列の一致 (1 つ・値のどれか) から読む ID を集める。ID として表せない値はどの行とも一致しないので外す
        static bool TryGetIds(FilterNode node, string column, Func<object, long?> toId, out List<long> ids)
        {
            ids = new List<long>();
            IEnumerable<object?> values;
            switch (node)
            {
                case PredicateNode { Operator: PredicateOperator.Equal } predicate when predicate.Column == column:
                    values = new[] { predicate.Value };
                    break;
                case ValuesNode set when set.Column == column:
                    values = set.Values;
                    break;
                case OrNode any when any.Children.Count != 0 && any.Children.All(e => e is PredicateNode { Operator: PredicateOperator.Equal } p && p.Column == column):
                    values = any.Children.Cast<PredicateNode>().Select(e => e.Value);
                    break;
                default:
                    return false;
            }
            foreach (var value in values)
            {
                if (value == null || toId(value) is not { } id) continue;
                if (!ids.Contains(id)) ids.Add(id);
            }
            return ids.Count <= MaxIdLookups;
        }

        // ---------------------------------------------------------------- メモリでの評価

        /// <summary>
        /// 読んだ行 (<see cref="MisocaValues.ToValues"/> の結果) で条件を評価する。3 値の論理 (空の値との比較は不明)。
        /// 文字の一致は大文字・小文字を区別し (序数)、部分一致は区別しない。文字の "" は null (読んだ時点で null)。
        /// </summary>
        internal static bool? Evaluate(FilterNode node, MisocaTableDefinition definition, Dictionary<string, object?> row)
        {
            switch (node)
            {
                case ConstNode constant:
                    return constant.Value;
                case NotNode not:
                    return !Evaluate(not.Child, definition, row);
                case AndNode and:
                    {
                        bool? result = true;
                        foreach (var child in and.Children)
                        {
                            var value = Evaluate(child, definition, row);
                            if (value == false) return false;
                            if (value == null) result = null;
                        }
                        return result;
                    }
                case OrNode or:
                    {
                        bool? result = false;
                        foreach (var child in or.Children)
                        {
                            var value = Evaluate(child, definition, row);
                            if (value == true) return true;
                            if (value == null) result = null;
                        }
                        return result;
                    }
                case ValuesNode values:
                    return values.Contains(MisocaValues.ToComparable(row.GetValueOrDefault(values.Column)));
                case PredicateNode predicate:
                    return EvaluatePredicate(predicate, definition, row);
                default:
                    throw new InvalidOperationException("Unexpected condition node: " + node.GetType().Name);
            }
        }

        static bool? EvaluatePredicate(PredicateNode predicate, MisocaTableDefinition definition, Dictionary<string, object?> row)
        {
            var column = definition.FindColumn(predicate.Column)!;
            var value = row.GetValueOrDefault(predicate.Column);
            switch (predicate.Operator)
            {
                case PredicateOperator.IsNull:
                    return value == null;
                case PredicateOperator.IsNotNull:
                    return value != null;
            }
            if (value == null || predicate.Value == null) return null;
            if (predicate.Operator == PredicateOperator.Like)
            {
                var text = value as string ?? MisocaValues.KeyText(value);
                var pattern = predicate.Value as string ?? MisocaValues.KeyText(predicate.Value);
                return text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
            }
            //列の種類で表せない値との比較は不明にする
            if (!MisocaValues.TryConvert(column.Kind, predicate.Value, out var right)) return null;
            var compare = MisocaValues.Compare(value, right);
            return predicate.Operator switch
            {
                PredicateOperator.Equal => compare == 0,
                PredicateOperator.NotEqual => compare != 0,
                PredicateOperator.LessThan => compare < 0,
                PredicateOperator.LessThanOrEqual => compare <= 0,
                PredicateOperator.GreaterThan => compare > 0,
                PredicateOperator.GreaterThanOrEqual => compare >= 0,
                _ => null,
            };
        }
    }
}
