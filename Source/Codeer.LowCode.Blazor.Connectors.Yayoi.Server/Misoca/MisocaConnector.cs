using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// Misoca (データソース 1 つ) を受け持つコネクター。本体が渡す問い合わせを Misoca API v3 の読み書きにする。
    /// 表と列は固定 (<see cref="MisocaTables"/>)。Misoca に任せるのは ID の一致での 1 件の読み出しだけで、それ以外の条件・並び・ページ・件数・結合・集計は、一覧を全部読んでメモリで処理する。
    /// 書き込みは作成 (POST)・状態の列の更新 (請求書の請求済・入金済。状態の操作の PUT / DELETE)・削除 (ごみ箱へ移す / 非表示にする操作) だけ。
    /// Misoca の公開の API に汎用の更新・削除は無いので、ほかの列の更新・操作の無い表の削除は断る。明細の表は読み取り専用。
    /// ホストは DbAccessor (Codeer.LowCode.Blazor.DbAccess) の Connectors に渡す:
    /// <c>new DbAccessor(dataSources) { Connectors = MisocaConnection.FromDataSources(dataSources).Select(e => new MisocaConnector(e)).ToArray() }</c>。
    /// Misoca への書き込みはトランザクションに入らない (1 件ごとに確定し、ロールバックで戻らない)。
    /// </summary>
    public class MisocaConnector : IDataSourceConnector
    {
        readonly MisocaConnection _connection;

        /// <param name="connection">Misoca への接続 (<see cref="MisocaConnection.FromDataSources"/>)。</param>
        public MisocaConnector(MisocaConnection connection)
        {
            _connection = connection;
        }

        internal MisocaConnection Connection => _connection;

        public string DataSourceName => _connection.Settings.Name;

        // ---------------------------------------------------------------- 定義

        Task<MisocaTableDefinition> GetDefinitionAsync(string table)
            => Task.FromResult(MisocaSchema.Find(table) ?? throw new MisocaException(
                $"Misoca data source '{DataSourceName}' has no table '{table}'. The tables are: {string.Join(", ", MisocaTables.All)}.", MisocaErrorKind.NotFound));

        public Task<List<DbTableDefinition>> GetTableDefinitionsAsync()
            => Task.FromResult(MisocaSchema.Tables.Select(e => e.ToTableDefinition(e.Name)).ToList());

        //表が無いときは、表の名前の一覧を入れた例外で伝える
        public async Task<DbTableDefinition?> GetTableDefinitionAsync(string tableName)
            => (await GetDefinitionAsync(tableName)).ToTableDefinition(tableName);

        // ---------------------------------------------------------------- 読み出し

        public async Task<ConnectorSelectResult> SelectAsync(ConnectorSelectQuery query)
        {
            var (rows, totalCount) = await QueryExecutor.ReadAsync(_connection, await QueryPlanner.SelectAsync(query, GetDefinitionAsync));
            return new ConnectorSelectResult { Rows = rows, TotalCount = totalCount };
        }

        public async Task<ConnectorAggregateResult> AggregateAsync(ConnectorAggregateQuery query)
            => await QueryExecutor.AggregateAsync(_connection, await QueryPlanner.AggregateAsync(query, GetDefinitionAsync));

        // ---------------------------------------------------------------- 書き込み

        /// <summary>
        /// 行を作る (POST)。書ける列だけを送り、読み取り専用の列 (ID・Misoca が決める値・計算の値) は黙って外す。明細 (items) は全部の行を 1 回で送る。
        /// 送り直さない (応答を失ったら結果不明の例外)。
        /// </summary>
        public async Task<ConnectorInsertResult> InsertAsync(ConnectorInsertCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            if (definition.Parent != null)
                throw new MisocaException($"Misoca table '{definition.Name}' is read-only (the lines are written through the column 'items' of '{definition.Parent.Name}' when it is created). Make the module not creatable (CanCreate: false).", MisocaErrorKind.NotSupported);
            if (command.KeyColumnNames.Count != 1 || command.KeyColumnNames[0] != MisocaTableDefinition.KeyColumn) throw IdNotKey(definition);
            var body = MisocaValues.CreateBody(definition, command.Values);
            var id = await _connection.CreateAsync(definition, body);
            //読み出しで返すキーの列の値と同じ型 (long)
            return new ConnectorInsertResult { KeyValues = new object[] { id } };
        }

        /// <summary>
        /// 状態の列を書き換える (請求書の請求済 invoice_status・入金済 payment_status と入金日)。Misoca の公開の API に汎用の更新は無く、
        /// 状態の操作 (PUT / DELETE invoice/{id}/submitted・paid) を列の更新として送る。ほかの列・ほかの表は書けない。
        /// <para>
        /// 手順: 行を ID で読み、ExpectedVersion (lock_version) と Where をメモリで確かめ、値が今と違う列だけを操作にして 1 つずつ送る
        /// (戻す操作 (DELETE) を先に・入金済を戻してから請求済を戻す、する操作 (PUT) を後に・請求済にしてから入金済にする)。
        /// Misoca に版つきの更新が無いので、確かめてから書くまでの間に入った別の更新は防げない。値が今と同じ列は送らない (読み取り専用の列も、今と同じ値なら黙って飛ばす)。
        /// 今と違う値を書けない列に入れたら、何も送らずに列名を並べた例外にする。
        /// 2 つ目の操作が失敗したら、1 つ目は書かれたまま残る (どこまで書いたかを例外の文言に入れる。送り直さない)。
        /// </para>
        /// <para>
        /// 外への影響: 請求済にすると、Misoca 側で弥生会計 Next への自動送信を設定している事業者では、請求書が会計の明細として送られる
        /// (Misoca の画面で請求済にしたときと同じ)。入金日 (invoice_payment_history_last_paid_on) は入金済にするときだけ添えられる。
        /// 入金済にするときの入金日は、Values にあればその値 (今と同じ値でも)、無ければ読んだ行の値を送る。どちらも空なら本文は空の JSON オブジェクト (Misoca の既定 = お支払い期限が入金日になる、と資料から読んだ)。
        /// </para>
        /// </summary>
        public async Task<ConnectorUpdateResult> UpdateAsync(ConnectorUpdateCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            if (definition.StateOperations.Count == 0) throw CannotUpdate(definition);
            if (command.Key.Count != 1 || command.Key[0].ColumnName != MisocaTableDefinition.KeyColumn) throw IdNotKey(definition);
            //値の列が表にあるか (読む前に分かる誤り)
            foreach (var value in command.Values)
            {
                if (definition.FindColumn(value.ColumnName) == null) throw NoColumn(definition, value.ColumnName);
            }
            if (command.ExpectedVersion != null && definition.FindColumn(command.ExpectedVersion.ColumnName) == null) throw NoColumn(definition, command.ExpectedVersion.ColumnName);

            //行を読み、キー・版・条件に合うかを確かめる (合わなければ書かずに false)
            if (ToId(command.Key[0].Value) is not { } id) return new ConnectorUpdateResult { IsUpdated = false };
            var row = await _connection.ReadRowAsync(definition, id);
            if (row == null || !MisocaValues.IsVisible(definition, row)) return new ConnectorUpdateResult { IsUpdated = false };
            if (command.ExpectedVersion is { } version && !IsSameValue(definition.FindColumn(version.ColumnName)!, row[version.ColumnName], version.Value))
                return new ConnectorUpdateResult { IsUpdated = false };
            var where = await QueryPlanner.FilterAsync(definition, command.Where, GetDefinitionAsync);
            if (!await QueryExecutor.IsMatchAsync(_connection, definition, where, row)) return new ConnectorUpdateResult { IsUpdated = false };

            //今と違う値の列 (版の列は Misoca が進めるので見ない)。requested は渡された値の全部 (入金日は今と同じ値でも送る)
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
            var requested = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var value in command.Values)
            {
                if (value.ColumnName == command.ExpectedVersion?.ColumnName) continue;
                var column = definition.FindColumn(value.ColumnName)!;
                requested[column.Name] = Normalize(value.Value);
                if (!IsSameValue(column, row[column.Name], value.Value)) changes[column.Name] = Normalize(value.Value);
            }
            var notWritable = changes.Keys.Where(e => !definition.IsUpdatable(e)).ToList();
            if (notWritable.Count != 0)
                throw new MisocaException($"Column(s) {string.Join(", ", notWritable.Select(e => "'" + e + "'"))} of Misoca table '{definition.Name}' cannot be updated. " +
                    $"Only the state columns ({string.Join(", ", definition.StateOperations.SelectMany(e => e.DateColumn == null ? new[] { e.Column } : new[] { e.Column, e.DateColumn }))}) can be updated. Nothing was sent to Misoca.",
                    MisocaErrorKind.InvalidRequest);

            var operations = PlanOperations(definition, row, changes, requested);
            var done = new List<string>();
            foreach (var (operation, put, body) in operations)
            {
                var name = (put ? "PUT " : "DELETE ") + operation.Path;
                try
                {
                    await _connection.SendOperationAsync(definition, id, operation.Path, put, body);
                }
                catch (MisocaException e)
                {
                    //1 つ目が 404 なら、確かめた後に行が無くなった (何も書いていない)
                    if (done.Count == 0 && e.StatusCode == System.Net.HttpStatusCode.NotFound) return new ConnectorUpdateResult { IsUpdated = false };
                    if (done.Count == 0) throw;
                    throw new MisocaException($"Updating row {id.ToString(CultureInfo.InvariantCulture)} of Misoca table '{definition.Name}' stopped at '{name}' after {string.Join(", ", done.Select(x => "'" + x + "'"))} was written (the written state remains in Misoca): {e.Message}",
                        e.Kind, e.StatusCode, e);
                }
                done.Add(name);
            }
            return new ConnectorUpdateResult { IsUpdated = true };
        }

        //状態の操作の並び (戻す操作を後ろの状態から先に、する操作を前の状態から順に)。値と組み合わせの誤りは何も送る前に例外。
        //する操作の日付 (入金日) は「変わったか」で決めない: 渡された値があればそれ、無ければ読んだ行の値。どちらも空なら空の JSON オブジェクトを本文にする (本文なしでは送らない)
        static List<(MisocaStateOperation Operation, bool Put, JsonObject? Body)> PlanOperations(MisocaTableDefinition definition, Dictionary<string, object?> row,
            Dictionary<string, object?> changes, Dictionary<string, object?> requested)
        {
            var clear = new List<(MisocaStateOperation, bool, JsonObject?)>();
            var set = new List<(MisocaStateOperation, bool, JsonObject?)>();
            foreach (var operation in definition.StateOperations)
            {
                var hasState = changes.TryGetValue(operation.Column, out var state);
                object? date = null;
                var hasDate = operation.DateColumn != null && changes.TryGetValue(operation.DateColumn, out date);
                bool? target = null;
                if (hasState)
                {
                    target = state != null && MisocaValues.TryConvert(MisocaColumnKind.Integer, state, out var number) && (decimal)number is 0m or 1m
                        ? (decimal)number == 1m
                        : throw new MisocaException($"Column '{operation.Column}' of Misoca table '{definition.Name}' takes 0 or 1. Nothing was sent to Misoca.", MisocaErrorKind.InvalidRequest);
                }
                //日付は「する」操作に添えるだけ。戻すときは空にしてよい (今と同じ値なら changes に入らない)
                if (hasDate && !(target == true || (target == false && date == null)))
                    throw new MisocaException($"Column '{operation.DateColumn}' of Misoca table '{definition.Name}' can be written only together with setting '{operation.Column}' to 1. Nothing was sent to Misoca.", MisocaErrorKind.InvalidRequest);
                if (target == null) continue;
                if (target == true)
                {
                    JsonObject? body = null;
                    if (operation.DateColumn != null)
                    {
                        body = new JsonObject();
                        var sendDate = requested.TryGetValue(operation.DateColumn, out var given) ? given : row.GetValueOrDefault(operation.DateColumn);
                        if (sendDate != null) body[operation.DateBodyKey!] = MisocaValues.ToJson(definition, definition.FindColumn(operation.DateColumn)!, sendDate);
                    }
                    set.Add((operation, true, body));
                }
                else
                {
                    clear.Insert(0, (operation, false, null));
                }
            }
            return clear.Concat(set).ToList();
        }

        /// <summary>
        /// 行をごみ箱へ移す (請求書) / 非表示にする (取引先・送り先)。PUT {ItemPath}/{id}/trashed。ごみ箱・非表示の行は読み出しに出ないので、削除と同じに見える (Misoca の画面からは戻せる)。
        /// 行が無い・既にごみ箱にある (非表示の) 行は何もしない。見積書・納品書・品目・明細の表は Misoca に操作が無いので断る。
        /// </summary>
        public async Task<ConnectorDeleteResult> DeleteAsync(ConnectorDeleteCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            if (definition.TrashPath == null)
                throw new MisocaException(definition.Parent != null
                    ? $"Misoca table '{definition.Name}' is read-only (the lines are written through the column 'items' of '{definition.Parent.Name}' when it is created). Make the module not deletable (CanDelete: false)."
                    : $"Rows of Misoca table '{definition.Name}' cannot be deleted (Misoca has no operation to move them to the trash). Make the module not deletable (CanDelete: false).",
                    MisocaErrorKind.NotSupported);
            if (command.Key.Count != 1 || command.Key[0].ColumnName != MisocaTableDefinition.KeyColumn) throw IdNotKey(definition);
            if (ToId(command.Key[0].Value) is not { } id) return new ConnectorDeleteResult();
            var row = await _connection.ReadRowAsync(definition, id);
            if (row == null || !MisocaValues.IsVisible(definition, row)) return new ConnectorDeleteResult();
            try
            {
                await _connection.SendOperationAsync(definition, id, definition.TrashPath, true, null);
            }
            catch (MisocaException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                //確かめた後に無くなった行
            }
            return new ConnectorDeleteResult();
        }

        static MisocaException CannotUpdate(MisocaTableDefinition definition)
            => new(definition.Parent != null
                ? $"Misoca table '{definition.Name}' is read-only (the lines are written through the column 'items' of '{definition.Parent.Name}' when it is created). Make the module read-only (CanUpdate: false)."
                : $"Rows of Misoca table '{definition.Name}' cannot be updated (the public API of Misoca has no general update). Make the module read-only after creation (CanUpdate: false).",
                MisocaErrorKind.NotSupported);

        static MisocaException NoColumn(MisocaTableDefinition definition, string column)
            => new($"Misoca table '{definition.Name}' has no column '{column}'.", MisocaErrorKind.InvalidRequest);

        //行の ID (正の整数)。表せない値は null (どの行とも合わない)
        static long? ToId(object? value)
        {
            if (value == null || !MisocaValues.TryConvert(MisocaColumnKind.Integer, value, out var converted)) return null;
            var number = (decimal)converted;
            return number == decimal.Truncate(number) && 0 < number && number <= long.MaxValue ? (long)number : null;
        }

        //空 (DBNull・長さ 0 の文字) は null
        static object? Normalize(object? value) => value is DBNull || value is string { Length: 0 } ? null : value;

        //読んだ値と書く値が同じか (列の種類の値にして比べる。どちらも空なら同じ)
        static bool IsSameValue(MisocaColumnDefinition column, object? current, object? value)
        {
            value = Normalize(value);
            if (current == null || value == null) return current == null && value == null;
            if (!MisocaValues.TryConvert(column.Kind, value, out var converted)) return false;
            if (column.Kind == MisocaColumnKind.Date && current is DateOnly date) current = date.ToDateTime(TimeOnly.MinValue);
            return MisocaValues.Compare(current, converted) == 0;
        }

        static MisocaException IdNotKey(MisocaTableDefinition definition)
            => new($"A row of Misoca table '{definition.Name}' is identified by its id. Bind the Id field to the column '{MisocaTableDefinition.KeyColumn}'.");
    }
}
