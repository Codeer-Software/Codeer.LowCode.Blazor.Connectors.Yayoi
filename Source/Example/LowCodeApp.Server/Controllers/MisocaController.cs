using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Extras.Server.AuditLog;
using LowCodeApp.Server.Infrastructure;
using LowCodeApp.Server.Yayoi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LowCodeApp.Server.Controllers
{
    /// <summary>
    /// Misoca の書類の PDF のダウンロードと、最初の認可 (トークンのファイルを作る)。
    /// PDF は、本体の読み出し (ログインしているユーザーの権限) でその行を読めることを確かめてから Misoca に取りに行く (GetInvoicePdfAsync などは権限を見ない)。
    /// </summary>
    [Authorize, AutoValidateAntiforgeryToken]
    [ApiController]
    public class MisocaController : ControllerBase, IAsyncDisposable
    {
        //認可の state を取っておく Cookie (認可の開始からコールバックまで)
        const string StateCookie = "misoca-authorization-state";

        readonly DataService _dataService;
        readonly AuditContext _audit;
        readonly IConfiguration _configuration;
        readonly ILogger<MisocaController> _logger;

        public MisocaController(DataService dataService, AuditContext audit, IConfiguration configuration, ILogger<MisocaController> logger)
        {
            _dataService = dataService;
            _audit = audit;
            _configuration = configuration;
            _logger = logger;
        }

        [NonAction]
        public async ValueTask DisposeAsync()
            => await _dataService.DisposeAsync();

        //書類の種類 (URL の名前) → モジュール名と PDF の取り方
        static readonly Dictionary<string, (string Module, Func<MisocaConnection, long, Task<byte[]?>> GetPdf)> Documents = new(StringComparer.Ordinal)
        {
            ["invoices"] = ("Invoice", (c, id) => c.GetInvoicePdfAsync(id)),
            ["estimates"] = ("Estimate", (c, id) => c.GetEstimatePdfAsync(id)),
            ["delivery_slips"] = ("DeliverySlip", (c, id) => c.GetDeliverySlipPdfAsync(id)),
        };

        [HttpGet("api/yayoi/misoca/{kind}/{id}/pdf"), Audit(AuditCategory.Export)]
        public async Task<IActionResult> GetPdfAsync(string kind, string id)
        {
            if (!Documents.TryGetValue(kind, out var document) || !long.TryParse(id, out var number)) return NotFound();
            _audit.AddTarget(document.Module, id, "Pdf");

            //本体の読み出しで読めるか (モジュール・行の閲覧の権限)。読めなければ、あるかどうかも伝えない
            var row = await ModuleRows.FindAsync(_dataService.ModuleDataIO, document.Module, id);
            if (row == null) return NotFound();

            var connection = FindConnection(_dataService.Design.DesignData.Modules.Find(document.Module)?.DataSourceName);
            if (connection == null) return NotFound();
            try
            {
                var pdf = await document.GetPdf(connection, number);
                if (pdf == null) return NotFound();
                Response.Headers.XContentTypeOptions = "nosniff";
                return File(pdf, "application/pdf", $"{kind}-{number}.pdf");
            }
            catch (MisocaException e)
            {
                _logger.LogWarning(e, "Misoca PDF failed. Kind={Kind}", e.Kind);
                return Problem(ExceptionHandlerUtils.MisocaMessage(e), statusCode: StatusCodes.Status502BadGateway);
            }
        }

        /// <summary>最初の認可を始める (管理者だけ)。Misoca の認可の画面へ送る。</summary>
        [HttpGet("api/yayoi/misoca/authorize")]
        public async Task<IActionResult> AuthorizeAsync()
        {
            if (!await IsAdministratorAsync()) return StatusCode(StatusCodes.Status403Forbidden);
            var authorization = CreateAuthorization(out var error);
            if (authorization == null) return Content(error, "text/plain; charset=utf-8");

            var state = MisocaAuthorization.CreateState();
            Response.Cookies.Append(StateCookie, state, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = Request.PathBase.Add("/api/yayoi/misoca").Value,
                MaxAge = TimeSpan.FromMinutes(10),
            });
            return Redirect(authorization.CreateAuthorizationUrl(RedirectUri, state, Scope));
        }

        /// <summary>Misoca からの戻り先。state を確かめて、認可コードをトークンに換える (トークンのファイルに書く)。</summary>
        [HttpGet("api/yayoi/misoca/callback")]
        public async Task<IActionResult> CallbackAsync(string? code, string? state, string? error)
        {
            if (!await IsAdministratorAsync()) return StatusCode(StatusCodes.Status403Forbidden);
            var expected = Request.Cookies[StateCookie];
            Response.Cookies.Delete(StateCookie, new CookieOptions { Path = Request.PathBase.Add("/api/yayoi/misoca").Value });
            if (string.IsNullOrEmpty(expected) || state != expected) return Content("認可をやり直してください (確認用の値が一致しません)。", "text/plain; charset=utf-8");
            if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code)) return Content("Misoca で認可されませんでした。", "text/plain; charset=utf-8");

            var authorization = CreateAuthorization(out var message);
            if (authorization == null) return Content(message, "text/plain; charset=utf-8");
            try
            {
                await authorization.ExchangeCodeAsync(code, RedirectUri);
            }
            catch (MisocaException e)
            {
                _logger.LogWarning(e, "Misoca authorization failed. Kind={Kind}", e.Kind);
                return Content("Misoca の認可に失敗しました: " + ExceptionHandlerUtils.MisocaMessage(e), "text/plain; charset=utf-8");
            }
            return Content("Misoca の認可が済みました。この画面を閉じてください。", "text/plain; charset=utf-8");
        }

        //認可の戻り先 (Misoca のアプリケーションの登録のコールバック URL と同じにする)。設定が無ければこのアプリの URL から作る
        string RedirectUri
            => _configuration["MisocaAuthorization:RedirectUri"] is { Length: > 0 } uri
                ? uri
                : $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/yayoi/misoca/callback";

        MisocaScope Scope => _configuration["MisocaAuthorization:Scope"] == "Read" ? MisocaScope.Read : MisocaScope.Write;

        //認可するデータソース (設定の MisocaAuthorization:DataSourceName) の設定から作る。トークンを更新する使い方 (TokenFile) でなければ null
        MisocaAuthorization? CreateAuthorization(out string error)
        {
            error = string.Empty;
            var name = _configuration["MisocaAuthorization:DataSourceName"] is { Length: > 0 } n ? n : "Misoca";
            var dataSource = SystemConfig.Instance.DataSources.FirstOrDefault(e => e.Name == name);
            try
            {
                var settings = dataSource == null ? null : MisocaConnectionSettings.FromDataSource(dataSource);
                if (settings == null || !settings.UsesTokenFile)
                {
                    error = $"データソース {name} は、トークンのファイルを使う Misoca の設定 (ClientId・ClientSecret・TokenFile) ではありません。";
                    return null;
                }
                return new MisocaAuthorization(settings);
            }
            catch (MisocaException e)
            {
                _logger.LogWarning(e, "Misoca settings are invalid.");
                error = $"データソース {name} の Misoca の設定に誤りがあります。";
                return null;
            }
        }

        static MisocaConnection? FindConnection(string? dataSourceName)
            => MisocaConnection.FromDataSources(SystemConfig.Instance.DataSources).FirstOrDefault(e => e.Settings.Name == dataSourceName);

        //管理者か (ユーザーモジュール AppUser の Role)
        async Task<bool> IsAdministratorAsync()
        {
            var user = await _dataService.ModuleDataIO.AuthorizationChecker.GetCurrentUserAsync();
            return user != null && ModuleRows.Text(user, "Role") == ExampleRoles.Administrator;
        }
    }
}
