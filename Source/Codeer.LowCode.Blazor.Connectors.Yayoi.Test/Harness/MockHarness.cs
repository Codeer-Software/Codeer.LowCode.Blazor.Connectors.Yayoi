using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DbAccess;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using Codeer.LowCode.Blazor.SystemSettings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Misoca.Mock;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness
{
    /// <summary>
    /// モック (Misoca.Mock) をプロセスの中で立て (実ポートは開かない)、本物のコネクターと本体の ModuleDataIO をつなぐ。
    /// データは mock-data.json (架空のサンプル。テストごとに作り直すので互いに影響しない)。データソースは "MI" (書けるトークン)。
    /// モジュール: ContactGroup (送り先の一覧 Contacts) / Contact (取引先へのリンク ContactGroup) / DealingItem /
    /// Invoice (送り先へのリンク Contact・明細 Items (JSON の列)) / InvoiceItem (明細の行モジュール) / Estimate / DeliverySlip /
    /// InvoiceLine (明細の表 invoice_items。請求書へのリンク Invoice) / EstimateLine (estimate_items)
    /// </summary>
    public sealed class MockHarness : IAsyncDisposable
    {
        public const string Host = "http://localhost";
        public const string DataSourceName = "MI";
        public const string WriteToken = "mock-access-token";
        public const string ReadToken = "mock-read-token";

        WebApplication _app = null!;
        public MockMisoca Mock { get; private set; } = null!;
        /// <summary>モックへの HTTP。</summary>
        public HttpMessageHandler Handler { get; private set; } = null!;
        internal MisocaConnection Connection { get; private set; } = null!;
        /// <summary>読み出しのやり直しで待とうとした時間 (実際には待たない)。</summary>
        public List<TimeSpan> Delays { get; } = new();
        public MisocaConnector Connector { get; private set; } = null!;
        public TestDbAccessor Accessor { get; private set; } = null!;
        public DesignData Design { get; private set; } = null!;
        public ModuleDataIO IO { get; private set; } = null!;

        MockHarness() { }

        sealed class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("U1");
        }

        public static string DataPath => Path.Combine(AppContext.BaseDirectory, "mock-data.json");

        /// <param name="connectionString">"Provider=Misoca;BaseUrl=http://localhost;" に続ける設定。既定は書けるトークン。</param>
        /// <param name="editMock">モックの挙動を変えるとき (接続を作る前に呼ぶ)。</param>
        /// <param name="editDesign">モジュールを足す・変えるとき。</param>
        public static async Task<MockHarness> StartAsync(string? connectionString = null, Action<MockMisoca>? editMock = null, Action<DesignData>? editDesign = null)
        {
            var h = new MockHarness { Mock = MockMisoca.FromFile(DataPath) };
            editMock?.Invoke(h.Mock);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            h._app = builder.Build();
            h._app.MapMockMisoca(h.Mock);
            await h._app.StartAsync();
            h.Handler = new AbortAsHttpRequestExceptionHandler(h._app.GetTestServer().CreateHandler());

            h.Connection = h.CreateConnection(CreateSettings(connectionString ?? "AccessToken=" + WriteToken));
            h.Connector = new MisocaConnector(h.Connection);
            h.Accessor = new TestDbAccessor(h.Connector);
            h.Design = CreateDesign();
            editDesign?.Invoke(h.Design);
            AdjustDesign(h.Design);
            h.IO = new ModuleDataIO(h.Design, new Auth(), h.Accessor, null!);
            return h;
        }

        internal static MisocaConnectionSettings CreateSettings(string connectionString, string name = DataSourceName)
            => MisocaConnectionSettings.FromDataSource(new DataSource
            {
                Name = name,
                DataSourceType = DataSourceType.Connector,
                ConnectionString = $"Provider=Misoca;BaseUrl={Host};" + connectionString,
            })!;

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        /// <summary>このモックへの新しい接続。やり直しは待たずに <see cref="Delays"/> に記録する。</summary>
        internal MisocaConnection CreateConnection(MisocaConnectionSettings settings)
            => new(settings, Handler)
            {
                Delay = e =>
                {
                    lock (Delays) Delays.Add(e);
                    return Task.CompletedTask;
                },
                Now = () => Mock.Now(),
            };

        /// <summary>このモックへの認可の補助。</summary>
        internal MisocaAuthorization CreateAuthorization(MisocaConnectionSettings settings)
            => new(settings, Handler) { Delay = _ => Task.CompletedTask, Now = () => Mock.Now() };

        // ---------------------------------------------------------------- デザイン

        static ModuleDesign Module(string name, string table)
            => new() { Name = name, DataSourceName = DataSourceName, DbTable = table, CanCreate = true, CanUpdate = true, CanDelete = true };

        static FieldVariableMatchCondition Link(string target, string variable)
            => new() { SearchTargetVariable = target, Comparison = MatchComparison.Equal, Variable = variable };

        internal static DesignData CreateDesign()
        {
            var d = new DesignData();
            var modules = (IEditableModuleDesign)d.Modules;

            var group = Module("ContactGroup", MisocaTables.ContactGroups);
            group.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            group.Fields.Add(new TextFieldDesign { Name = "RecipientName", DbColumn = "recipient_name" });
            group.Fields.Add(new TextFieldDesign { Name = "RecipientRuby", DbColumn = "recipient_ruby" });
            group.Fields.Add(new TextFieldDesign { Name = "RecipientTitle", DbColumn = "recipient_title" });
            group.Fields.Add(new TextFieldDesign { Name = "TaxOption", DbColumn = "tax_option" });
            group.Fields.Add(new TextFieldDesign { Name = "InvoiceMailSubject", DbColumn = "mail_settings_subjects_invoice" });
            group.Fields.Add(new BooleanFieldDesign { Name = "Trashed", DbColumn = "trashed" });
            group.Fields.Add(new DateTimeFieldDesign { Name = "CreatedAt", DbColumn = "created_at", SaveAsUtc = true });
            group.Fields.Add(new ListFieldDesign
            {
                Name = "Contacts",
                SearchCondition = new SearchCondition("Contact") { Condition = MultiMatchCondition.And(Link("ContactGroup.Value", "Id.Value")) },
            });
            modules.Add(group);

            var contact = Module("Contact", MisocaTables.Contacts);
            contact.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            contact.Fields.Add(new LinkFieldDesign
            {
                Name = "ContactGroup",
                DbColumn = "contact_group_id",
                SearchCondition = new SearchCondition("ContactGroup"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "RecipientName.Value",
            });
            contact.Fields.Add(new TextFieldDesign { Name = "RecipientCode", DbColumn = "recipient_code" });
            contact.Fields.Add(new TextFieldDesign { Name = "RecipientName", DbColumn = "recipient_name" });
            contact.Fields.Add(new TextFieldDesign { Name = "RecipientNotes", DbColumn = "recipient_notes" });
            contact.Fields.Add(new TextFieldDesign { Name = "MailAddress", DbColumn = "recipient_mail_address" });
            contact.Fields.Add(new TextFieldDesign { Name = "ZipCode", DbColumn = "recipient_zip_code" });
            contact.Fields.Add(new TextFieldDesign { Name = "Address1", DbColumn = "recipient_address1" });
            contact.Fields.Add(new BooleanFieldDesign { Name = "Favorited", DbColumn = "favorited" });
            contact.Fields.Add(new TextFieldDesign { Name = "ContactGroup.RecipientRuby", DbColumn = "recipient_ruby" });
            modules.Add(contact);

            var item = Module("DealingItem", MisocaTables.DealingItems);
            item.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            item.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "name" });
            item.Fields.Add(new NumberFieldDesign { Name = "UnitPrice", DbColumn = "unit_price" });
            item.Fields.Add(new TextFieldDesign { Name = "UnitName", DbColumn = "unit_name" });
            item.Fields.Add(new TextFieldDesign { Name = "TaxType", DbColumn = "tax_type" });
            item.Fields.Add(new BooleanFieldDesign { Name = "ExcludingWithholdingTax", DbColumn = "excluding_withholding_tax" });
            modules.Add(item);

            var invoice = Module("Invoice", MisocaTables.Invoices);
            invoice.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            invoice.Fields.Add(new TextFieldDesign { Name = "InvoiceNumber", DbColumn = "invoice_number" });
            invoice.Fields.Add(new DateFieldDesign { Name = "IssueDate", DbColumn = "issue_date" });
            invoice.Fields.Add(new DateFieldDesign { Name = "PaymentDueOn", DbColumn = "payment_due_on" });
            invoice.Fields.Add(new TextFieldDesign { Name = "Subject", DbColumn = "subject" });
            invoice.Fields.Add(new LinkFieldDesign
            {
                Name = "Contact",
                DbColumn = "contact_id",
                SearchCondition = new SearchCondition("Contact"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "RecipientName.Value",
            });
            invoice.Fields.Add(new TextFieldDesign { Name = "RecipientName", DbColumn = "recipient_name" });
            invoice.Fields.Add(new NumberFieldDesign { Name = "InvoiceStatus", DbColumn = "invoice_status" });
            invoice.Fields.Add(new NumberFieldDesign { Name = "PaymentStatus", DbColumn = "payment_status" });
            invoice.Fields.Add(new BooleanFieldDesign { Name = "Issued", DbColumn = "issued" });
            invoice.Fields.Add(new DateFieldDesign { Name = "LastPaidOn", DbColumn = "invoice_payment_history_last_paid_on" });
            invoice.Fields.Add(new DateTimeFieldDesign { Name = "ArchivedAt", DbColumn = "archived_at", SaveAsUtc = true });
            invoice.Fields.Add(new DateTimeFieldDesign { Name = "CreatedAt", DbColumn = "created_at", SaveAsUtc = true });
            invoice.Fields.Add(new TextFieldDesign { Name = "Notes", DbColumn = "body_notes" });
            invoice.Fields.Add(new TextFieldDesign { Name = "SenderName", DbColumn = "body_sender_name1" });
            invoice.Fields.Add(new NumberFieldDesign { Name = "Subtotal", DbColumn = "body_total_amount" });
            invoice.Fields.Add(new NumberFieldDesign { Name = "Tax", DbColumn = "body_tax" });
            invoice.Fields.Add(new NumberFieldDesign { Name = "Total", DbColumn = "body_total_amount_including_tax" });
            invoice.Fields.Add(new ListFieldDesign
            {
                Name = "Items",
                DbColumn = "items",
                SearchCondition = new SearchCondition("InvoiceItem") { LimitCount = null },
                CanCreate = true,
                CanUpdate = true,
                CanDelete = true,
            });
            //リンク越しの項目 (結合先の列)
            invoice.Fields.Add(new TextFieldDesign { Name = "Contact.RecipientNotes", DbColumn = "recipient_notes" });
            invoice.Fields.Add(new TextFieldDesign { Name = "Contact.RecipientCode", DbColumn = "recipient_code" });
            modules.Add(invoice);
            modules.Add(CreateItemModule());

            var estimate = Module("Estimate", MisocaTables.Estimates);
            estimate.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            estimate.Fields.Add(new TextFieldDesign { Name = "EstimateNumber", DbColumn = "estimate_number" });
            estimate.Fields.Add(new DateFieldDesign { Name = "IssueDate", DbColumn = "issue_date" });
            estimate.Fields.Add(new NumberFieldDesign { Name = "Total", DbColumn = "body_total_amount_including_tax" });
            modules.Add(estimate);

            var slip = Module("DeliverySlip", MisocaTables.DeliverySlips);
            slip.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            slip.Fields.Add(new TextFieldDesign { Name = "DeliverySlipNumber", DbColumn = "delivery_slip_number" });
            slip.Fields.Add(new DateFieldDesign { Name = "DeliveryDate", DbColumn = "delivery_date" });
            modules.Add(slip);

            //明細の表 (読み取り専用。作成・更新・削除はコネクターが断ることを確かめるため、ここでは許してある)
            var invoiceLine = Module("InvoiceLine", MisocaTables.InvoiceItems);
            invoiceLine.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            invoiceLine.Fields.Add(new LinkFieldDesign
            {
                Name = "Invoice",
                DbColumn = "invoice_id",
                SearchCondition = new SearchCondition("Invoice"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "InvoiceNumber.Value",
            });
            invoiceLine.Fields.Add(new NumberFieldDesign { Name = "LineNumber", DbColumn = "line_number" });
            invoiceLine.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "name" });
            invoiceLine.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "quantity" });
            invoiceLine.Fields.Add(new NumberFieldDesign { Name = "UnitPrice", DbColumn = "unit_price" });
            invoiceLine.Fields.Add(new NumberFieldDesign { Name = "Price", DbColumn = "price" });
            invoiceLine.Fields.Add(new TextFieldDesign { Name = "TaxType", DbColumn = "tax_type" });
            invoiceLine.Fields.Add(new TextFieldDesign { Name = "Invoice.InvoiceNumber", DbColumn = "invoice_number" });
            modules.Add(invoiceLine);

            var estimateLine = Module("EstimateLine", MisocaTables.EstimateItems);
            estimateLine.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "id" });
            estimateLine.Fields.Add(new NumberFieldDesign { Name = "EstimateId", DbColumn = "estimate_id" });
            estimateLine.Fields.Add(new NumberFieldDesign { Name = "LineNumber", DbColumn = "line_number" });
            estimateLine.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "name" });
            estimateLine.Fields.Add(new NumberFieldDesign { Name = "Price", DbColumn = "price" });
            modules.Add(estimateLine);
            return d;
        }

        /// <summary>請求書の明細 items の行モジュール (ルートの JsonField "Json" とノードに結線したフィールド)。</summary>
        internal static ModuleDesign CreateItemModule()
        {
            var line = new ModuleDesign { Name = "InvoiceItem" };
            var json = new JsonFieldDesign { Name = "Json" };
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "name", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "quantity", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "unit_price", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "unit_name", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "tax_type", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "price", NodeType = JsonNodeType.Number });
            line.Fields.Add(json);
            line.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "name" });
            line.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "quantity" });
            line.Fields.Add(new NumberFieldDesign { Name = "UnitPrice", DbColumn = "unit_price" });
            line.Fields.Add(new TextFieldDesign { Name = "UnitName", DbColumn = "unit_name" });
            line.Fields.Add(new TextFieldDesign { Name = "TaxType", DbColumn = "tax_type" });
            line.Fields.Add(new NumberFieldDesign { Name = "Price", DbColumn = "price" });
            return line;
        }

        //実行時のデザインの読み込み (DesignDataFileManager) と同じ正規化。リンク先のリンク (ドット名) のフィールドを合成する。
        //本体の internal なので、テストだけリフレクションで呼ぶ (シリーズのほかのコネクターのテストと同じ)
        internal static void AdjustDesign(DesignData d)
        {
            var adjust = typeof(DesignData).Assembly.GetType("Codeer.LowCode.Blazor.DesignLogic.ModuleDesignConsistencyLogic")!
                .GetMethod("Adjust", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, new[] { typeof(DesignData) })!;
            adjust.Invoke(null, new object[] { d });
        }

        // ---------------------------------------------------------------- 確かめる道具

        /// <summary>API の要求 (/api/v3。user/me を除く)。</summary>
        public List<MockRecordedRequest> ApiRequests
            => Mock.Requests.Where(e => e.Path.StartsWith(MockMisoca.ApiPath + "/", StringComparison.Ordinal) && e.Path != MockMisoca.ApiPath + "/user/me").ToList();

        /// <summary>一覧の要求 (GET /api/v3/{表})。</summary>
        public List<MockRecordedRequest> ListReads(string table) => ApiRequests.Where(e => e.Method == "GET" && e.Path == MockMisoca.ApiPath + "/" + table).ToList();

        /// <summary>1 件の要求 (GET /api/v3/{単数}/{id})。</summary>
        public List<MockRecordedRequest> ItemReads(string itemPath)
            => ApiRequests.Where(e => e.Method == "GET" && e.Path.StartsWith(MockMisoca.ApiPath + "/" + itemPath + "/", StringComparison.Ordinal) && !e.Path.EndsWith("/pdf", StringComparison.Ordinal)).ToList();

        public List<MockRecordedRequest> Writes => ApiRequests.Where(e => e.Method != "GET").ToList();
    }

    /// <summary>ModuleDataIO に渡すアクセサ (SQL のデータソースは無く、Misoca のデータソースはコネクター)。表の定義の static なキャッシュを持たない。</summary>
    public sealed class TestDbAccessor : DbAccessor
    {
        public TestDbAccessor(params IDataSourceConnector[] connectors) : base([]) => Connectors = connectors;

        public override DbTableDefinitionCache? DbTableDefinitionCache => null;
    }

    /// <summary>
    /// TestServer はサーバーが接続を切ると (モックの Abort) OperationCanceledException などを投げる。
    /// 実際の通信 (SocketsHttpHandler) で接続が切れたときと同じ HttpRequestException にする (送った後の切断 = 分類なし)。
    /// </summary>
    sealed class AbortAsHttpRequestExceptionHandler : DelegatingHandler
    {
        public AbortAsHttpRequestExceptionHandler(HttpMessageHandler inner) : base(inner) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            catch (Exception e) when (e is not HttpRequestException && !cancellationToken.IsCancellationRequested)
            {
                throw new HttpRequestException("The connection was closed by the server: " + e.Message, e);
            }
        }
    }

    /// <summary>モックを相手にしたテストの共通の道具。</summary>
    public static class MockTestUtil
    {
        public static FieldValueMatchCondition Match(string variable, MatchComparison comparison, object? value)
            => new() { SearchTargetVariable = variable, Comparison = comparison, Value = value == null ? new NullValue() : value as MultiTypeValue ?? MultiTypeValue.Create(value) };

        public static MatchConditionBase Not(MatchConditionBase condition)
        {
            var not = MultiMatchCondition.And(condition);
            ((MultiMatchCondition)not).IsNot = true;
            return not;
        }

        public static string Id(ModuleData data) => ((IdFieldData)data.Fields["Id"]).Value!;

        public static T? Field<T>(ModuleData data, string name) where T : FieldDataBase
            => data.Fields.TryGetValue(name, out var value) ? (T)value : null;

        public static long LongId(this JsonObject row) => row["id"]!.GetValue<long>();

        public static string IdText(this JsonObject row) => row.LongId().ToString(CultureInfo.InvariantCulture);

        /// <summary>行の項目の文字 (null・"" は null)。入れ子は "body.notes" のように . でたどる。</summary>
        public static string? Text(this JsonObject row, string path)
        {
            JsonNode? node = row;
            foreach (var name in path.Split('.')) node = node is JsonObject o ? o[name] : null;
            if (node is not JsonValue v) return null;
            if (v.TryGetValue<string>(out var s)) return s.Length == 0 ? null : s;
            return v.ToJsonString();
        }

        public static decimal? Number(this JsonObject row, string path)
            => row.Text(path) is { } s ? decimal.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) : null;

        public static bool IsTrashed(this JsonObject row) => row["trashed"] is JsonValue v && v.GetValue<bool>();

        public static bool IsInTrash(this JsonObject row) => row["trashed_at"] != null;

        public static MisocaException? FindMisocaException(Exception? e)
        {
            for (; e != null; e = e.InnerException) if (e is MisocaException m) return m;
            return null;
        }
    }
}
