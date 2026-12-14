using Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server
{
    /// <summary>
    /// Misoca のデータソースの表名 (モジュールの DbTable)。表と列は固定 (Misoca API v3 の公開 Swagger の定義から作った。テナントごとに変わらない)。
    /// </summary>
    public static class MisocaTables
    {
        /// <summary>取引先 (GET /contact_groups)。</summary>
        public const string ContactGroups = "contact_groups";
        /// <summary>送り先 (GET /contacts)。請求書などの contact_id はこの表の id。</summary>
        public const string Contacts = "contacts";
        /// <summary>品目 (GET /dealing_items)。</summary>
        public const string DealingItems = "dealing_items";
        /// <summary>請求書 (GET /invoices)。</summary>
        public const string Invoices = "invoices";
        /// <summary>見積書 (GET /estimates)。</summary>
        public const string Estimates = "estimates";
        /// <summary>納品書 (GET /delivery_slips)。</summary>
        public const string DeliverySlips = "delivery_slips";
        /// <summary>請求書の明細 (読み取り専用。請求書の items を 1 行ずつに開いたもの)。</summary>
        public const string InvoiceItems = "invoice_items";
        /// <summary>見積書の明細 (読み取り専用)。</summary>
        public const string EstimateItems = "estimate_items";
        /// <summary>納品書の明細 (読み取り専用)。</summary>
        public const string DeliverySlipItems = "delivery_slip_items";

        /// <summary>全部の表名。</summary>
        public static IReadOnlyList<string> All { get; } = MisocaSchema.Tables.Select(e => e.Name).ToList();
    }
}

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Server.Misoca
{
    /// <summary>列の種類 (.NET の型)。</summary>
    enum MisocaColumnKind
    {
        /// <summary>文字。</summary>
        String,
        /// <summary>整数 (ID・状態・版)。.NET では long。</summary>
        Integer,
        /// <summary>数 (金額・数量)。.NET では decimal。</summary>
        Decimal,
        /// <summary>真偽。</summary>
        Bool,
        /// <summary>日付 (format: date)。.NET では DateOnly。</summary>
        Date,
        /// <summary>日時 (format: date-time)。.NET では UTC の DateTime。</summary>
        DateTime,
        /// <summary>JSON の配列 (明細・振込先)。値は JSON の文字。</summary>
        Json,
    }

    /// <summary>
    /// 一覧に出ない行の印。一覧は「ごみ箱 (非表示) でない行」を返すので、ID で 1 件読んだ行も同じ規則で外す (読み方で見える行が変わらないように)。
    /// </summary>
    enum MisocaHiddenRule
    {
        /// <summary>隠れた行の無い表。</summary>
        None,
        /// <summary>trashed_at に値がある行はごみ箱 (請求書・見積書・納品書)。</summary>
        TrashedAt,
        /// <summary>trashed が true の行は非表示 (取引先・送り先)。</summary>
        TrashedFlag,
    }

    /// <summary>列 1 つ。</summary>
    sealed class MisocaColumnDefinition
    {
        /// <summary>列名 (モジュールの DbColumn)。API の JSON のプロパティ名。入れ子のオブジェクトの中の項目は「親の名前_項目名」(body_total_amount など)。</summary>
        public string Name { get; init; } = string.Empty;
        public MisocaColumnKind Kind { get; init; }
        /// <summary>API の JSON の中の位置 (入れ子のオブジェクトは複数)。</summary>
        public string[] Path { get; init; } = Array.Empty<string>();
        /// <summary>作成 (POST) で送れる列。false の列は作成では送らずに黙って外す (ID・Misoca が決める値・計算の値)。</summary>
        public bool IsWritable { get; init; }
        /// <summary>Swagger の説明 (日本語)。</summary>
        public string Label { get; init; } = string.Empty;
    }

    /// <summary>
    /// 状態の操作 1 つ (Swagger の PUT / DELETE {ItemPath}/{id}/{Path})。状態の列 (0 / 1) の更新に結ぶ: 1 にするのが PUT、0 にするのが DELETE。
    /// </summary>
    sealed class MisocaStateOperation
    {
        /// <summary>状態の列 (invoice_status など)。</summary>
        public string Column { get; init; } = string.Empty;
        /// <summary>操作のパス ({ItemPath}/{id}/ の後ろ)。</summary>
        public string Path { get; init; } = string.Empty;
        /// <summary>日付を添えて送る操作の、日付の列 (入金日 = invoice_payment_history_last_paid_on)。無ければ null。</summary>
        public string? DateColumn { get; init; }
        /// <summary>日付を送る本文の項目 (paid_on)。</summary>
        public string? DateBodyKey { get; init; }
    }

    /// <summary>表 1 つ。</summary>
    sealed class MisocaTableDefinition
    {
        /// <summary>行の ID の列。</summary>
        internal const string KeyColumn = "id";

        /// <summary>明細の表の、明細の順番 (1 から) の列。</summary>
        internal const string LineNumberColumn = "line_number";

        /// <summary>表名 (モジュールの DbTable)。</summary>
        public string Name { get; init; } = string.Empty;
        /// <summary>一覧のパス (v3 からの相対。invoices など)。</summary>
        public string ListPath { get; init; } = string.Empty;
        /// <summary>一覧のクエリ (ごみ箱を除く・1 ページの件数)。空なら付けない。</summary>
        public string ListQuery { get; init; } = string.Empty;
        /// <summary>
        /// 一覧が page・per_page を持つ (書類・品目)。次のページは Link の URL をたどらず、最初の要求のクエリ + page=n+1 で自分で組む (Link は「次があるか」の印にだけ使う)。
        /// 持たない一覧 (取引先・送り先) は Link の URL をたどる。
        /// </summary>
        public bool IsPaged => ListQuery.Contains("per_page=", StringComparison.Ordinal);
        /// <summary>1 件・作成のパス (invoice など。1 件は {ItemPath}/{id}、作成は POST {ItemPath})。</summary>
        public string ItemPath { get; init; } = string.Empty;
        public MisocaHiddenRule HiddenRule { get; init; }
        /// <summary>PDF を取れる表 (GET {ItemPath}/{id}/pdf)。</summary>
        public bool HasPdf { get; init; }
        /// <summary>明細 (items) の行で作成のときに送れる項目。明細の無い表は空。</summary>
        public IReadOnlyList<string> WritableItemKeys { get; init; } = Array.Empty<string>();
        /// <summary>状態の操作 (更新で書ける列)。無い表は更新できない。</summary>
        public IReadOnlyList<MisocaStateOperation> StateOperations { get; init; } = Array.Empty<MisocaStateOperation>();
        /// <summary>ごみ箱へ移す (非表示にする) 操作のパス (PUT {ItemPath}/{id}/{TrashPath})。削除に結ぶ。無い表は削除できない。</summary>
        public string? TrashPath { get; init; }
        /// <summary>明細の表の、親の表 (明細は親の items を開いて読む)。明細の表でなければ null。</summary>
        public MisocaTableDefinition? Parent { get; init; }
        /// <summary>明細の表の、親の ID の列 (invoice_id など)。</summary>
        public string ParentIdColumn { get; init; } = string.Empty;
        public List<MisocaColumnDefinition> Columns { get; } = new();

        public MisocaColumnDefinition? FindColumn(string name) => Columns.FirstOrDefault(e => e.Name == name);

        /// <summary>行を並べ切る列 (並びの指定のあとに足す。普通の表は ID、明細の表は親の ID と順番)。</summary>
        public IReadOnlyList<string> OrderKeys => Parent == null ? new[] { KeyColumn } : new[] { ParentIdColumn, LineNumberColumn };

        /// <summary>更新で書ける列 (状態の列と、状態の操作に添える日付の列)。</summary>
        public bool IsUpdatable(string column) => StateOperations.Any(e => e.Column == column || e.DateColumn == column);

        /// <summary>本体に返す表の定義。全部の列が空を持てる (IsNullable)。日時は UTC の時点 (IsUtcInstant)。</summary>
        public DbTableDefinition ToTableDefinition(string name) => new()
        {
            Name = name,
            Columns = Columns.Select(e => new DbColumnDefinition
            {
                Name = e.Name,
                NetTypeFullName = NetType(e.Kind),
                RawDbTypeName = "misoca_" + e.Kind.ToString().ToLowerInvariant(),
                IsNullable = true,
                IsUtcInstant = e.Kind == MisocaColumnKind.DateTime,
            }).ToList(),
        };

        internal static string NetType(MisocaColumnKind kind) => kind switch
        {
            MisocaColumnKind.Integer => typeof(long).FullName!,
            MisocaColumnKind.Decimal => typeof(decimal).FullName!,
            MisocaColumnKind.Bool => typeof(bool).FullName!,
            MisocaColumnKind.Date => typeof(DateOnly).FullName!,
            MisocaColumnKind.DateTime => typeof(DateTime).FullName!,
            _ => typeof(string).FullName!,
        };
    }

    /// <summary>
    /// 表と列の定義 (Misoca API v3 の公開 Swagger: https://app.misoca.jp/api/v3/swagger_doc の ApiEntity_* と post* の定義から作った)。
    /// 書ける列 (W) は post* の定義にある項目。それ以外 (ID・Misoca が決める値・計算の値・作成の定義に無い項目) は読み取り専用。
    /// </summary>
    static class MisocaSchema
    {
        const bool W = true;
        const bool R = false;

        static MisocaColumnDefinition C(string name, MisocaColumnKind kind, bool writable, string label, params string[] path)
            => new() { Name = name, Kind = kind, IsWritable = writable, Label = label, Path = path.Length == 0 ? new[] { name } : path };

        static MisocaColumnDefinition S(string name, bool writable, string label) => C(name, MisocaColumnKind.String, writable, label);

        //入れ子のオブジェクトの中の項目 (列名は「親_項目」)
        static MisocaColumnDefinition N(string parent, string name, MisocaColumnKind kind, bool writable, string label)
            => C(parent + "_" + name, kind, writable, label, parent, name);

        static MisocaColumnDefinition N2(string parent, string child, string name, bool writable, string label)
            => C(parent + "_" + child + "_" + name, MisocaColumnKind.String, writable, label, parent, child, name);

        static MisocaTableDefinition Table(string name, string listPath, string listQuery, string itemPath, MisocaHiddenRule hidden, bool hasPdf,
            IReadOnlyList<string> itemKeys, IEnumerable<MisocaColumnDefinition> columns, string? trashPath = null, IReadOnlyList<MisocaStateOperation>? states = null)
        {
            var table = new MisocaTableDefinition
            {
                Name = name,
                ListPath = listPath,
                ListQuery = listQuery,
                ItemPath = itemPath,
                HiddenRule = hidden,
                HasPdf = hasPdf,
                WritableItemKeys = itemKeys,
                TrashPath = trashPath,
                StateOperations = states ?? Array.Empty<MisocaStateOperation>(),
            };
            table.Columns.AddRange(columns);
            return table;
        }

        //明細の表 (親の items を 1 行ずつに開く。読み取り専用)。列は 行の ID (「親の ID:順番」の文字)・親の ID・順番・明細の項目
        static MisocaTableDefinition ItemTable(string name, MisocaTableDefinition parent, string parentIdColumn, string parentLabel, IEnumerable<MisocaColumnDefinition> itemColumns)
        {
            var table = new MisocaTableDefinition
            {
                Name = name,
                HiddenRule = MisocaHiddenRule.None,
                Parent = parent,
                ParentIdColumn = parentIdColumn,
            };
            table.Columns.Add(C(MisocaTableDefinition.KeyColumn, MisocaColumnKind.String, R, $"明細のID (「{parentLabel}ID:順番」の文字。例 123:1)"));
            table.Columns.Add(C(parentIdColumn, MisocaColumnKind.Integer, R, $"{parentLabel}ID ({parent.Name} の id)"));
            table.Columns.Add(C(MisocaTableDefinition.LineNumberColumn, MisocaColumnKind.Integer, R, "明細の順番 (1 から)"));
            table.Columns.AddRange(itemColumns);
            return table;
        }

        static IEnumerable<MisocaColumnDefinition> ItemColumns(bool isInvoice)
        {
            if (isInvoice) yield return C("transaction_date", MisocaColumnKind.Date, R, "納品日");
            yield return S("name", R, "品目");
            yield return C("unit_price", MisocaColumnKind.Decimal, R, "単価");
            yield return C("quantity", MisocaColumnKind.Decimal, R, "数量");
            yield return C("price", MisocaColumnKind.Decimal, R, "金額");
            yield return S("unit_name", R, "単位");
            yield return S("tax_type", R, "消費税区分 (STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外)");
            if (isInvoice) yield return C("excluding_withholding_tax", MisocaColumnKind.Bool, R, "源泉徴収税フラグ");
        }

        //ごみ箱 (書類) / 非表示 (取引先・送り先) の操作 (PUT {単数}/{id}/trashed)
        const string Trashed = "trashed";

        //請求書の状態: 請求済 (PUT/DELETE invoice/{id}/submitted)・入金済 (PUT/DELETE invoice/{id}/paid。PUT は本文に入金日 paid_on)
        static readonly MisocaStateOperation[] InvoiceStates =
        {
            new() { Column = "invoice_status", Path = "submitted" },
            new() { Column = "payment_status", Path = "paid", DateColumn = "invoice_payment_history_last_paid_on", DateBodyKey = "paid_on" },
        };

        /// <summary>一覧の 1 ページの件数 (Swagger の per_page の上限)。</summary>
        internal const int PerPage = 100;

        //請求書・見積書・納品書: ごみ箱を除く未処理と処理済 (type=untrashed)・1 ページ 100 件
        static readonly string DocumentListQuery = "type=untrashed&per_page=" + PerPage;

        //書類 (請求書・見積書・納品書) の本文 (body) の共通の列
        static IEnumerable<MisocaColumnDefinition> DocumentBody(bool hasNonEntry)
        {
            const string b = "body";
            yield return N(b, "sender_name1", MisocaColumnKind.String, W, "自社名1");
            yield return N(b, "sender_name2", MisocaColumnKind.String, W, "自社名2");
            yield return N(b, "sender_name3", MisocaColumnKind.String, W, "自社名3");
            yield return N(b, "sender_zip_code", MisocaColumnKind.String, W, "自社郵便番号");
            yield return N(b, "sender_address1", MisocaColumnKind.String, W, "自社住所1");
            yield return N(b, "sender_address2", MisocaColumnKind.String, W, "自社住所2");
            yield return N(b, "sender_address3", MisocaColumnKind.String, W, "自社住所3");
            yield return N(b, "sender_tel", MisocaColumnKind.String, W, "自社TEL");
            yield return N(b, "sender_fax", MisocaColumnKind.String, W, "自社FAX");
            yield return N(b, "sender_email", MisocaColumnKind.String, W, "自社Email");
            yield return N(b, "sender_registration_number", MisocaColumnKind.String, W, "登録番号");
            yield return N(b, "recipient_zip_code", MisocaColumnKind.String, R, "取引先郵便番号");
            yield return N(b, "recipient_address1", MisocaColumnKind.String, R, "取引先住所1");
            yield return N(b, "recipient_address2", MisocaColumnKind.String, R, "取引先住所2");
            yield return N(b, "recipient_name1", MisocaColumnKind.String, R, "取引先名1");
            yield return N(b, "recipient_name2", MisocaColumnKind.String, R, "取引先名2");
            yield return N(b, "recipient_name3", MisocaColumnKind.String, R, "取引先名3");
            yield return N(b, "recipient_name4", MisocaColumnKind.String, R, "取引先名4");
            yield return N(b, "recipient_title", MisocaColumnKind.String, R, "取引先敬称");
            yield return N(b, "notes", MisocaColumnKind.String, W, "備考");
            yield return N(b, "private_sender_memo", MisocaColumnKind.String, R, "社内メモ");
            yield return N(b, "tax_option", MisocaColumnKind.String, W, hasNonEntry
                ? "消費税設定 (INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(請求時に計算))"
                : "消費税設定 (INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税))");
            yield return N(b, "tax_rounding_policy", MisocaColumnKind.String, W, "消費税端数処理 (CEIL: 切り上げ, FLOOR: 切り捨て, ROUND: 四捨五入)");
        }

        static IEnumerable<MisocaColumnDefinition> DocumentTotals()
        {
            yield return N("body", "total_amount", MisocaColumnKind.Decimal, R, "小計");
            yield return N("body", "tax", MisocaColumnKind.Decimal, R, "消費税");
            yield return N("body", "total_amount_including_tax", MisocaColumnKind.Decimal, R, "合計");
        }

        static IEnumerable<MisocaColumnDefinition> DocumentTail()
        {
            yield return C("items", MisocaColumnKind.Json, W, "明細 (JSON の配列)");
            yield return C("contact_id", MisocaColumnKind.Integer, W, "送り先ID (送り先の id)");
            yield return C("lock_version", MisocaColumnKind.Integer, R, "楽観ロックバージョン");
            yield return C("created_at", MisocaColumnKind.DateTime, R, "作成日");
            yield return C("updated_at", MisocaColumnKind.DateTime, R, "更新日");
        }

        static IEnumerable<MisocaColumnDefinition> DocumentRecipient()
        {
            yield return C("issued", MisocaColumnKind.Bool, R, "発行済かどうか");
            yield return C("user_id", MisocaColumnKind.Integer, R, "ユーザID");
            yield return S("recipient_name", R, "取引先名");
            yield return S("recipient_title", R, "取引先敬称");
            yield return S("recipient_notes", R, "担当者");
            yield return S("subject", W, "件名");
        }

        static readonly string[] InvoiceItemKeys = { "transaction_date", "name", "quantity", "unit_price", "unit_name", "tax_type", "excluding_withholding_tax" };
        static readonly string[] DocumentItemKeys = { "name", "quantity", "unit_price", "unit_name", "tax_type" };

        internal static readonly IReadOnlyList<MisocaTableDefinition> Tables = CreateTables();

        static List<MisocaTableDefinition> CreateTables()
        {
            var tables = CreateMainTables();
            MisocaTableDefinition Of(string name) => tables.First(e => e.Name == name);
            tables.Add(ItemTable(MisocaTables.InvoiceItems, Of(MisocaTables.Invoices), "invoice_id", "請求書", ItemColumns(true)));
            tables.Add(ItemTable(MisocaTables.EstimateItems, Of(MisocaTables.Estimates), "estimate_id", "見積書", ItemColumns(false)));
            tables.Add(ItemTable(MisocaTables.DeliverySlipItems, Of(MisocaTables.DeliverySlips), "delivery_slip_id", "納品書", ItemColumns(false)));
            return tables;
        }

        static List<MisocaTableDefinition> CreateMainTables() => new()
        {
            Table(MisocaTables.ContactGroups, "contact_groups", string.Empty, "contact_group", MisocaHiddenRule.TrashedFlag, false, Array.Empty<string>(), new[]
            {
                C("id", MisocaColumnKind.Integer, R, "取引先ID"),
                C("user_id", MisocaColumnKind.Integer, R, "ユーザID"),
                S("recipient_name", W, "取引先名"),
                S("recipient_ruby", W, "ふりがな"),
                S("recipient_title", W, "敬称"),
                N2("mail_settings", "subjects", "estimate", W, "メールの件名:見積書"),
                N2("mail_settings", "subjects", "delivery_slip", W, "メールの件名:納品書"),
                N2("mail_settings", "subjects", "invoice", W, "メールの件名:請求書"),
                N2("mail_settings", "subjects", "simplified_invoice", W, "メールの件名:領収書"),
                C("trashed", MisocaColumnKind.Bool, R, "非表示にされたかどうか"),
                C("trashed_at", MisocaColumnKind.DateTime, R, "非表示にされた日時"),
                S("tax_option", W, "消費税設定 (USE_SENDER: 自社情報の設定, INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(納品書のみ請求時に計算))"),
                S("corporate_number", R, "法人番号"),
                S("peppol_id", W, "Peppol ID"),
                C("lock_version", MisocaColumnKind.Integer, R, "楽観ロックバージョン"),
                C("created_at", MisocaColumnKind.DateTime, R, "作成日"),
                C("updated_at", MisocaColumnKind.DateTime, R, "更新日"),
                C("bank_accounts", MisocaColumnKind.Json, W, "振込先 (JSON の配列。[{\"detail\": \"...\"}])"),
            }, Trashed),
            Table(MisocaTables.Contacts, "contacts", string.Empty, "contact", MisocaHiddenRule.TrashedFlag, false, Array.Empty<string>(), new[]
            {
                C("id", MisocaColumnKind.Integer, R, "送り先ID"),
                C("contact_group_id", MisocaColumnKind.Integer, W, "取引先ID (取引先の id)"),
                C("user_id", MisocaColumnKind.Integer, R, "ユーザID"),
                S("recipient_code", W, "管理コード"),
                S("recipient_name", W, "名前"),
                S("recipient_ruby", W, "ふりがな"),
                S("recipient_title", W, "敬称"),
                S("recipient_notes", W, "担当者"),
                S("recipient_mail_address", W, "メールアドレス"),
                S("recipient_mail_address_cc", W, "メールアドレス(CC)"),
                S("recipient_tel_no", W, "電話番号"),
                S("recipient_fax_no", W, "FAX番号"),
                S("memo", W, "覚え書きメモ欄"),
                C("favorited", MisocaColumnKind.Bool, R, "お気に入りかどうか"),
                C("favorited_at", MisocaColumnKind.DateTime, R, "お気に入りにした日時"),
                C("trashed", MisocaColumnKind.Bool, R, "非表示にされたかどうか"),
                C("trashed_at", MisocaColumnKind.DateTime, R, "非表示にされた日時"),
                S("recipient_zip_code", W, "送付先郵便番号"),
                S("recipient_address1", W, "送付先住所1"),
                S("recipient_address2", W, "送付先住所2"),
                S("recipient_name1", W, "送付先名称1"),
                S("recipient_name2", W, "送付先名称2"),
                S("recipient_name3", W, "送付先名称3"),
                S("recipient_name4", W, "送付先名称4"),
                S("recipient_title2", W, "送付先敬称"),
                S("tax_option", W, "消費税設定 (USE_SENDER: 自社情報の設定, INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(納品書のみ請求時に計算))"),
                S("corporate_number", R, "法人番号"),
                C("lock_version", MisocaColumnKind.Integer, R, "楽観ロックバージョン"),
                C("created_at", MisocaColumnKind.DateTime, R, "作成日"),
                C("updated_at", MisocaColumnKind.DateTime, R, "更新日"),
            }, Trashed),
            Table(MisocaTables.DealingItems, "dealing_items", "per_page=" + PerPage, "dealing_item", MisocaHiddenRule.None, false, Array.Empty<string>(), new[]
            {
                C("id", MisocaColumnKind.Integer, R, "品目ID"),
                S("name", W, "品番・品名"),
                C("unit_price", MisocaColumnKind.Decimal, W, "単価"),
                S("unit_name", W, "単位"),
                C("excluding_withholding_tax", MisocaColumnKind.Bool, W, "源泉徴収税フラグ"),
                S("tax_type", W, "消費税区分 (USE_SENDER: 自社情報の設定, STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外)"),
                C("lock_version", MisocaColumnKind.Integer, R, "楽観ロックバージョン"),
                C("created_at", MisocaColumnKind.DateTime, R, "作成日"),
                C("updated_at", MisocaColumnKind.DateTime, R, "更新日"),
            }),
            Table(MisocaTables.Invoices, "invoices", DocumentListQuery, "invoice", MisocaHiddenRule.TrashedAt, true, InvoiceItemKeys, new[]
            {
                C("id", MisocaColumnKind.Integer, R, "請求書ID"),
                C("issue_date", MisocaColumnKind.Date, W, "発行日 (請求日)"),
                C("payment_due_on", MisocaColumnKind.Date, W, "お支払い期限"),
                C("archived_at", MisocaColumnKind.DateTime, R, "処理済みに移動した日時"),
                C("trashed_at", MisocaColumnKind.DateTime, R, "ごみ箱に移動した日時"),
                S("invoice_number", W, "請求書番号"),
                C("invoice_status", MisocaColumnKind.Integer, R, "請求ステータス (0 / 1)"),
                C("payment_status", MisocaColumnKind.Integer, R, "入金ステータス (0 / 1)"),
                N("invoice_payment_history", "last_paid_on", MisocaColumnKind.Date, R, "最新の入金日"),
            }.Concat(DocumentRecipient()).Concat(DocumentBody(false)).Concat(new[]
            {
                N("body", "withholding_tax_type", MisocaColumnKind.String, W, "源泉徴収税設定 (None: なし, JapaneseStandard: あり(復興税なし), JapaneseStandardWithReconstructionTax: あり(復興税あり))"),
                N("body", "amount_of_withholding_tax", MisocaColumnKind.Decimal, R, "源泉徴収税額"),
            }).Concat(DocumentTotals()).Concat(new[]
            {
                N("body", "bank_accounts", MisocaColumnKind.Json, W, "振込先 (JSON の配列。[{\"detail\": \"...\"}])"),
            }).Concat(DocumentTail()), Trashed, InvoiceStates),
            Table(MisocaTables.Estimates, "estimates", DocumentListQuery, "estimate", MisocaHiddenRule.TrashedAt, true, DocumentItemKeys, new[]
            {
                C("id", MisocaColumnKind.Integer, R, "見積書ID"),
                C("issue_date", MisocaColumnKind.Date, W, "発行日"),
                C("expire_date", MisocaColumnKind.Date, W, "有効期限"),
                C("archived_at", MisocaColumnKind.DateTime, R, "処理済みに移動した日時"),
                C("trashed_at", MisocaColumnKind.DateTime, R, "ごみ箱に移動した日時"),
                S("estimate_number", W, "見積書番号"),
                C("estimate_status", MisocaColumnKind.Integer, R, "発行ステータス (0 / 1)"),
                C("payment_status", MisocaColumnKind.Integer, R, "受注ステータス (0 / 1)"),
            }.Concat(DocumentRecipient()).Concat(DocumentBody(false)).Concat(DocumentTotals()).Concat(DocumentTail())),
            Table(MisocaTables.DeliverySlips, "delivery_slips", DocumentListQuery, "delivery_slip", MisocaHiddenRule.TrashedAt, true, DocumentItemKeys, new[]
            {
                C("id", MisocaColumnKind.Integer, R, "納品書ID"),
                C("issue_date", MisocaColumnKind.Date, W, "発行日"),
                C("delivery_date", MisocaColumnKind.Date, W, "納品日"),
                C("archived_at", MisocaColumnKind.DateTime, R, "処理済みに移動した日時"),
                C("trashed_at", MisocaColumnKind.DateTime, R, "ごみ箱に移動した日時"),
                S("delivery_slip_number", W, "納品書番号"),
                C("delivery_slip_status", MisocaColumnKind.Integer, R, "発行ステータス (0 / 1)"),
                C("payment_status", MisocaColumnKind.Integer, R, "納品ステータス (0 / 1)"),
            }.Concat(DocumentRecipient()).Concat(DocumentBody(true)).Concat(DocumentTotals()).Concat(DocumentTail())),
        };

        /// <summary>表の定義 (表名は大文字・小文字も同じ)。無ければ null。</summary>
        internal static MisocaTableDefinition? Find(string tableName) => Tables.FirstOrDefault(e => e.Name == tableName);
    }
}
