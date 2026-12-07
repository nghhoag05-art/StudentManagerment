using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentManagement.Application.Csv;
using StudentManagement.Domain.Constants;
using StudentManagement.Infrastructure.Auth;

namespace StudentManagement.Controllers;

[ProtectedRoute]
[Authorize(Roles = UserRoles.Admin)]
public sealed class DataTransferController(ICsvDatasetStrategyFactory strategyFactory) : Controller
{
    [HttpGet]
    public IActionResult Index()
    {
        ViewBag.Strategies = strategyFactory.GetAll();
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Export(string dataset, CancellationToken cancellationToken)
    {
        ICsvDatasetStrategy strategy;
        try
        {
            strategy = strategyFactory.Resolve(dataset);
        }
        catch (ArgumentException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }

        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{strategy.ExportFileName}\"";
        await strategy.ExportToStreamAsync(Response.Body, cancellationToken);
        return new EmptyResult();
    }

    [HttpGet]
    public IActionResult Template(string dataset)
    {
        ICsvDatasetStrategy strategy;
        try
        {
            strategy = strategyFactory.Resolve(dataset);
        }
        catch (ArgumentException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }

        var content = $"{CsvStreamEngine.FormatLine(strategy.TemplateHeaders)}\r\n{CsvStreamEngine.FormatLine(strategy.SampleRow)}\r\n";
        var utf8Bom = Encoding.UTF8.GetPreamble();
        var bodyBytes = Encoding.UTF8.GetBytes(content);
        var bytes = new byte[utf8Bom.Length + bodyBytes.Length];
        Buffer.BlockCopy(utf8Bom, 0, bytes, 0, utf8Bom.Length);
        Buffer.BlockCopy(bodyBytes, 0, bytes, utf8Bom.Length, bodyBytes.Length);
        return File(bytes, "text/csv; charset=utf-8", $"mau-{strategy.DatasetKey}.csv");
    }

    [HttpGet]
    public IActionResult Import() => RedirectToAction(nameof(Index));

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(52_428_800)] // 50 MB for large CSV datasets
    public async Task<IActionResult> Import(string dataset, IFormFile? file, CancellationToken cancellationToken)
    {
        ViewBag.Strategies = strategyFactory.GetAll();

        if (file is null || file.Length == 0)
        {
            TempData["Error"] = "Vui lòng chọn tệp CSV hợp lệ để nhập dữ liệu.";
            return View(nameof(Index));
        }

        if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Chỉ hỗ trợ định dạng tệp .csv (UTF-8).";
            return View(nameof(Index));
        }

        try
        {
            var strategy = strategyFactory.Resolve(dataset);
            if (!strategy.SupportsImport)
            {
                TempData["Error"] = $"Danh mục '{strategy.DisplayName}' chỉ hỗ trợ xuất CSV.";
                return View(nameof(Index));
            }

            await using var stream = file.OpenReadStream();
            var report = await strategy.ImportFromStreamAsync(stream, cancellationToken);
            ViewBag.ImportReport = report;
            TempData["Notice"] = $"Đã xử lý {report.TotalRowsRead} dòng CSV ({strategy.DisplayName}) trong {report.ElapsedMilliseconds} ms: thêm mới {report.InsertedCount}, cập nhật {report.UpdatedCount}, lỗi/bỏ qua {report.ErrorCount}.";
            return View(nameof(Index));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            TempData["Error"] = ex.Message;
            return View(nameof(Index));
        }
    }
}
