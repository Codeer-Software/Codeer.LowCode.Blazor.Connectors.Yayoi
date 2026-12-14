using Codeer.LowCode.Blazor.Extras.Server.AuditLog;
using LowCodeApp.Server.Infrastructure;
using LowCodeApp.Server.Yayoi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LowCodeApp.Server.Controllers
{
    /// <summary>
    /// 弥生販売のファイルの取込と、弥生販売の受注の取込ファイル・弥生会計 Next の仕訳のファイルの出力 (画面のボタンのスクリプトから呼ぶ)。
    /// 取込・作成の結果はレコード (HanbaiImport・FileExport) の状態と文言に書くので、画面は呼んだ後に読み直す。応答は成否と文言の JSON。
    /// </summary>
    [Authorize, AutoValidateAntiforgeryToken]
    [ApiController]
    public class YayoiFilesController : ControllerBase, IAsyncDisposable
    {
        readonly DataService _dataService;
        readonly AuditContext _audit;

        public YayoiFilesController(DataService dataService, AuditContext audit)
        {
            _dataService = dataService;
            _audit = audit;
        }

        [NonAction]
        public async ValueTask DisposeAsync()
            => await _dataService.DisposeAsync();

        public sealed class TargetRequest
        {
            public string? Id { get; set; }
        }

        [HttpPost("api/yayoi/hanbai/import"), Audit(AuditCategory.DataWrite)]
        public async Task<IActionResult> ImportAsync(TargetRequest request)
        {
            _audit.AddTarget(YayoiFileService.ImportModule, request.Id, "Import");
            var result = await new YayoiFileService(_dataService.ModuleDataIO, HttpContext).ImportAsync(request.Id);
            return Ok(new { isSucceeded = result.IsSucceeded, message = result.Message });
        }

        [HttpPost("api/yayoi/export/prepare"), Audit(AuditCategory.DataWrite)]
        public async Task<IActionResult> PrepareExportAsync(TargetRequest request)
        {
            _audit.AddTarget(YayoiFileService.ExportModule, request.Id, "Prepare");
            var result = await new YayoiFileService(_dataService.ModuleDataIO, HttpContext).PrepareExportAsync(request.Id);
            return Ok(new { isSucceeded = result.IsSucceeded, message = result.Message });
        }

        [HttpGet("api/yayoi/export/{id}/download"), Audit(AuditCategory.Export)]
        public async Task<IActionResult> DownloadAsync(string id)
        {
            _audit.AddTarget(YayoiFileService.ExportModule, id, "Download");
            var (file, message) = await new YayoiFileService(_dataService.ModuleDataIO, HttpContext).DownloadAsync(id);
            if (file == null) return Content(message, "text/plain; charset=utf-8");
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(file.Content, file.ContentType, file.FileName);
        }
    }
}
