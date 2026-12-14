using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using Codeer.LowCode.Blazor.SystemSettings;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// Misoca への接続 (認可したユーザー 1 人)。トークンと利用者の確かめを持つので、アプリの中で使い回す
    /// (<see cref="FromDataSources"/> は同じ設定に同じ接続を返す)。
    /// </summary>
    public sealed class MisocaConnection
    {
        static readonly ConcurrentDictionary<string, Lazy<MisocaConnection>> _shared = new();

        readonly MisocaHttpClient _client;

        public MisocaConnectionSettings Settings { get; }

        //テストで待ち時間・時刻を差し替える口
        internal Func<TimeSpan, Task> Delay
        {
            get => _client.Delay;
            set => _client.Delay = value;
        }

        internal Func<DateTimeOffset> Now
        {
            get => _client.Now;
            set => _client.Now = value;
        }

        internal MisocaHttpClient Client => _client;

        /// <summary>ID の一致も Misoca に任せず、いつも一覧を全部読んでメモリで評価する (任せる道と任せない道の差分のテスト用)。</summary>
        internal bool ForceFullScan { get; set; }

        public MisocaConnection(MisocaConnectionSettings settings)
            : this(settings, null)
        {
        }

        /// <param name="handler">HTTP の送信を差し替えるとき (テスト)。null なら既定。</param>
        internal MisocaConnection(MisocaConnectionSettings settings, HttpMessageHandler? handler)
        {
            settings.Validate();
            Settings = settings;
            _client = new MisocaHttpClient(settings, handler);
        }

        /// <summary>
        /// データソースの中から Misoca 用 (ConnectionString が Provider=Misoca) のものを接続にする。同じ設定には同じ接続を返す。
        /// 接続文字列が誤っていれば MisocaException。
        /// </summary>
        public static List<MisocaConnection> FromDataSources(IEnumerable<DataSource> dataSources)
        {
            var list = new List<MisocaConnection>();
            foreach (var dataSource in dataSources)
            {
                var settings = MisocaConnectionSettings.FromDataSource(dataSource);
                if (settings == null) continue;
                //誤った設定を、正しい設定で作った既存の接続に相乗りさせない
                settings.Validate();
                list.Add(_shared.GetOrAdd(settings.GetIdentityKey(), _ => new Lazy<MisocaConnection>(() => new MisocaConnection(settings))).Value);
            }
            return list;
        }

        // ---------------------------------------------------------------- 読み出し

        static MisocaException TooManyRows(int maxRows)
            => new($"The query read more than {maxRows.ToString(CultureInfo.InvariantCulture)} rows from Misoca (MaxRows of the Misoca data source). " +
                "Misoca reads the whole list of a table except for an 'equal' condition on id. Raise MaxRows.", MisocaErrorKind.InvalidRequest);

        string ItemUrl(MisocaTableDefinition definition, long id) => definition.ItemPath + "/" + id.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// 行を読む (列名 → .NET の値)。一覧に出ない行 (ごみ箱・非表示) は、ID で読んだときも返さない。同じ ID の行は 1 度だけ。
        /// 明細の表は親の表の行を読んで items を 1 行ずつに開く (source の ID は親の ID)。
        /// 受け取る行 (明細の表では、親の行と開いた明細の行のどちらも) が maxRows を超えたらエラー。順序は決まっていない。
        /// </summary>
        /// <remarks>
        /// 一覧の要素に明細 (items) の項目が無い親の行は、items の列を持たない (値が null の列と区別する)。
        /// その列を使う所は <see cref="FillItemsAsync"/> で 1 件ずつ読んで補う (使わなければ読まない)。
        /// </remarks>
        internal async Task<List<Dictionary<string, object?>>> ReadRowsAsync(MisocaTableDefinition definition, RowSource source, int maxRows)
        {
            if (definition.Parent != null) return await ReadItemRowsAsync(definition, source, maxRows);

            var hasItems = HasItemsColumn(definition);
            var fromList = source is AllRows;
            var rows = new List<Dictionary<string, object?>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            await ReadElementsAsync(definition, source, maxRows, item =>
            {
                var values = MisocaValues.ToValues(definition, item);
                if (MisocaValues.IsVisible(definition, values) && seen.Add(MisocaValues.KeyText(values[MisocaTableDefinition.KeyColumn]!)))
                {
                    //一覧の要素に items が無い (1 件の応答に無ければ明細なし = null のまま)
                    if (hasItems && fromList && !item.TryGetProperty(ItemsColumn, out _)) values.Remove(ItemsColumn);
                    rows.Add(values);
                }
                return rows.Count;
            });
            return rows;
        }

        /// <summary>明細の JSON の列の名前 (書類の表の items)。</summary>
        internal const string ItemsColumn = "items";

        /// <summary>明細の JSON の列 (items) を持つ表 (請求書・見積書・納品書) か。</summary>
        internal static bool HasItemsColumn(MisocaTableDefinition definition) => definition.Parent == null && definition.FindColumn(ItemsColumn) != null;

        /// <summary>
        /// 一覧で読んだために items の列を持たない行 (<see cref="ReadRowsAsync"/>) を、1 件ずつ ID で読み直して補う (明細の表と同じ。要求は行の数だけ増える)。
        /// 読み直しで行が無くなっていれば null。同じ行 (参照) は 1 度だけ読む。
        /// </summary>
        internal async Task FillItemsAsync(MisocaTableDefinition definition, IEnumerable<Dictionary<string, object?>?> rows)
        {
            if (!HasItemsColumn(definition)) return;
            var done = new HashSet<Dictionary<string, object?>>(ReferenceEqualityComparer.Instance);
            foreach (var row in rows)
            {
                if (row == null || row.ContainsKey(ItemsColumn) || !done.Add(row)) continue;
                var id = (long)row[MisocaTableDefinition.KeyColumn]!;
                row[ItemsColumn] = await ReadElementAsync(definition, id) is { } item ? MisocaValues.ToValues(definition, item)[ItemsColumn] : null;
            }
        }

        //明細の表: 親の行を読み、items を開く。一覧の要素に items の項目が無ければ、その親を 1 件ずつ読み直す
        async Task<List<Dictionary<string, object?>>> ReadItemRowsAsync(MisocaTableDefinition definition, RowSource source, int maxRows)
        {
            var parent = definition.Parent!;
            var rows = new List<Dictionary<string, object?>>();
            var seen = new HashSet<long>();
            var withoutItems = new List<long>();
            void Expand(long parentId, JsonElement items)
            {
                if (items.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return;
                if (items.ValueKind != JsonValueKind.Array)
                    throw new MisocaException($"Misoca returned 'items' of '{parent.Name}' that is not a JSON array (table '{definition.Name}').", MisocaErrorKind.Unknown);
                var line = 0;
                foreach (var item in items.EnumerateArray()) rows.Add(MisocaValues.ToItemValues(definition, parentId, ++line, item));
                if (maxRows < rows.Count) throw TooManyRows(maxRows);
            }
            //親の行。見える行は items を開く (一覧の要素に items が無ければ後で読み直す。1 件の応答に無ければ明細なし)
            bool Visit(JsonElement item, bool fromList)
            {
                var values = MisocaValues.ToValues(parent, item);
                if (!MisocaValues.IsVisible(parent, values)) return false;
                var parentId = (long)values[MisocaTableDefinition.KeyColumn]!;
                if (!seen.Add(parentId)) return false;
                if (item.TryGetProperty(ItemsColumn, out var items)) Expand(parentId, items);
                else if (fromList) withoutItems.Add(parentId);
                return true;
            }

            var isList = source is AllRows;
            var parents = 0;
            await ReadElementsAsync(parent, source, maxRows, item =>
            {
                if (Visit(item, isList)) parents++;
                return Math.Max(parents, rows.Count);
            });
            foreach (var parentId in withoutItems)
            {
                seen.Remove(parentId);
                if (await ReadElementAsync(parent, parentId) is { } item) Visit(item, false);
            }
            return rows;
        }

        //1 件を ID で読む (GET {ItemPath}/{id})。無ければ null
        async Task<JsonElement?> ReadElementAsync(MisocaTableDefinition definition, long id)
        {
            try
            {
                using var response = await _client.SendAsync(HttpMethod.Get, ItemUrl(definition, id), null, true);
                if (response.Json?.RootElement is not { ValueKind: JsonValueKind.Object } item)
                    throw new MisocaException($"Misoca: the response of a row of table '{definition.Name}' is not a JSON object.", MisocaErrorKind.Unknown);
                return item.Clone();
            }
            catch (MisocaException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                //無い行
                return null;
            }
        }

        //Misoca の要素 (JSON のオブジェクト) を順に add に渡す。add は受け取った行の数を返す (maxRows を超えたらエラー)
        async Task ReadElementsAsync(MisocaTableDefinition definition, RowSource source, int maxRows, Func<JsonElement, int> add)
        {
            if (source is RowsById byId)
            {
                if (maxRows < byId.Ids.Count) throw TooManyRows(maxRows);
                foreach (var id in byId.Ids)
                {
                    if (await ReadElementAsync(definition, id) is { } item) add(item);
                }
                return;
            }

            //page・per_page を持つ一覧は、次のページを最初の要求のクエリ + page=n+1 で組む (Link の URL がクエリ (type=untrashed など) を引き継ぐとは限らないので、Link は「次があるか」の印にだけ使う)。
            //持たない一覧は Link の URL をたどる (API のパスの中かは SendAsync が確かめる)
            var first = definition.ListPath + (definition.ListQuery.Length == 0 ? string.Empty : "?" + definition.ListQuery);
            string? url = first;
            var pageNumber = 1;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            while (url != null)
            {
                using var response = await _client.SendAsync(HttpMethod.Get, url, null, true);
                if (response.Json?.RootElement is not { ValueKind: JsonValueKind.Array } page)
                    throw new MisocaException($"Misoca: the response of the list of table '{definition.Name}' is not a JSON array.", MisocaErrorKind.Unknown);
                var count = 0;
                var received = 0;
                var hasNewId = false;
                foreach (var item in page.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    count++;
                    if (item.TryGetProperty(MisocaTableDefinition.KeyColumn, out var id) && seenIds.Add(id.GetRawText())) hasNewId = true;
                    received = add(item);
                }
                if (maxRows < received) throw TooManyRows(maxRows);
                if (response.NextUrl == null) break;
                //空のページの先に次がある・同じページをくり返す (たどる URL が同じ・組んだページに新しい行が無い) 応答は、終わらないことがあるので止める
                url = definition.IsPaged ? first + (first.Contains('?') ? "&" : "?") + "page=" + (++pageNumber).ToString(CultureInfo.InvariantCulture) : response.NextUrl;
                if (count == 0 || (definition.IsPaged ? !hasNewId : !visited.Add(url)))
                    throw new MisocaException($"Misoca: the pages of the list of table '{definition.Name}' did not end (an empty page or the same page with a next link).", MisocaErrorKind.Unknown);
            }
        }

        /// <summary>1 行を ID で読む (列名 → .NET の値)。無い行は null。一覧に出ない行 (ごみ箱・非表示) も返す (隠れているかは呼ぶ側が IsVisible で見る)。</summary>
        internal async Task<Dictionary<string, object?>?> ReadRowAsync(MisocaTableDefinition definition, long id)
            => await ReadElementAsync(definition, id) is { } item ? MisocaValues.ToValues(definition, item) : null;

        // ---------------------------------------------------------------- 書き込み

        /// <summary>行を作る (POST {ItemPath})。作った行の ID を返す。送り直さない。</summary>
        internal async Task<long> CreateAsync(MisocaTableDefinition definition, JsonObject body)
        {
            using var response = await _client.SendAsync(HttpMethod.Post, definition.ItemPath, body, false);
            if (response.Json?.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("id", out var id))
            {
                if (id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var number) && 0 < number) return number;
                if (id.ValueKind == JsonValueKind.String && long.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var text) && 0 < text) return text;
            }
            throw new MisocaException($"Misoca accepted the creation of a row of '{definition.Name}' but did not return its id. Check the data in Misoca before retrying.", MisocaErrorKind.WriteResultUnknown);
        }

        /// <summary>
        /// 行の状態の操作を送る (PUT / DELETE {ItemPath}/{id}/{path})。PUT は状態にする・DELETE は戻す。送り直さない。
        /// 失敗は MisocaException (行が無ければ StatusCode が 404)。
        /// </summary>
        internal async Task SendOperationAsync(MisocaTableDefinition definition, long id, string path, bool put, JsonObject? body)
        {
            using var response = await _client.SendAsync(put ? HttpMethod.Put : HttpMethod.Delete, ItemUrl(definition, id) + "/" + path, body, false);
        }

        // ---------------------------------------------------------------- PDF

        /// <summary>
        /// 請求書の PDF (GET /invoice/{id}/pdf)。無ければ null。
        /// 権限は確かめない (この請求書を利用者に見せてよいかは、ホストが本体の読み出し (ModuleDataIO) で確かめてから呼ぶ)。
        /// </summary>
        public Task<byte[]?> GetInvoicePdfAsync(long id) => GetPdfAsync(MisocaTables.Invoices, id);

        /// <summary>見積書の PDF (GET /estimate/{id}/pdf)。無ければ null。権限は確かめない (<see cref="GetInvoicePdfAsync"/>)。</summary>
        public Task<byte[]?> GetEstimatePdfAsync(long id) => GetPdfAsync(MisocaTables.Estimates, id);

        /// <summary>納品書の PDF (GET /delivery_slip/{id}/pdf)。無ければ null。権限は確かめない (<see cref="GetInvoicePdfAsync"/>)。</summary>
        public Task<byte[]?> GetDeliverySlipPdfAsync(long id) => GetPdfAsync(MisocaTables.DeliverySlips, id);

        async Task<byte[]?> GetPdfAsync(string table, long id)
        {
            var definition = MisocaSchema.Find(table)!;
            if (id <= 0) return null;
            try
            {
                using var response = await _client.SendAsync(HttpMethod.Get, ItemUrl(definition, id) + "/pdf", null, true, true);
                return response.Bytes;
            }
            catch (MisocaException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }
    }
}
