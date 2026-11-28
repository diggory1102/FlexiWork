using FW.Application.Common.Interfaces;
using FW.Application.Common.Models;
using FW.Infrastructure.Database;
using Microsoft.AspNetCore.Mvc;

namespace FW.API.Controllers;

/// <summary>
/// Hai mức kiểm tra:
/// <c>/api/healthcheck</c> — tiến trình còn sống (Render dựa vào đây để quyết định khởi động lại);
/// <c>/api/healthcheck/ready</c> — CSDL và bộ nhớ đệm trả lời được (dùng cho giám sát và kiểm tra sau triển khai).
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class HealthCheckController : ControllerBase
{
    private static readonly TimeSpan DependencyTimeout = TimeSpan.FromSeconds(5);

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ILogger<HealthCheckController> _logger;

    public HealthCheckController(IDbConnectionFactory connectionFactory, ILogger<HealthCheckController> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    [HttpGet]
    public IActionResult Get()
    {
        return Ok(ApiResponse<object>.SuccessResult(new
        {
            Status = "Healthy",
            Environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production",
            Framework = ".NET 8.0",
            SystemTime = DateTime.UtcNow
        }, "Hệ thống FlexiWork Backend đang hoạt động ổn định."));
    }

    /// <summary>200 khi mọi thành phần phụ thuộc trả lời được; 503 kèm tên thành phần đang lỗi.</summary>
    [HttpGet("ready")]
    public async Task<IActionResult> Ready([FromServices] ICacheService cache, CancellationToken cancellationToken)
    {
        var results = await Task.WhenAll(
            CheckAsync("database", PingDatabaseAsync, cancellationToken),
            CheckAsync("cache", token => cache.ExistsAsync("health:ready", token), cancellationToken));

        var failed = results.OfType<string>().ToList();
        if (failed.Count == 0)
        {
            return Ok(ApiResponse<object>.SuccessResult(new { Status = "Ready" }, "Cơ sở dữ liệu và bộ nhớ đệm đang hoạt động."));
        }
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            ApiResponse.FailureResult($"Hệ thống chưa sẵn sàng: {string.Join(", ", failed)}.", failed));
    }

    private async Task PingDatabaseAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>Trả về tên thành phần nếu nó không trả lời trong thời hạn; chi tiết lỗi chỉ ghi vào log.</summary>
    private async Task<string?> CheckAsync(string name, Func<CancellationToken, Task> probe, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DependencyTimeout);
        try
        {
            // WaitAsync: thư viện Redis không nhận CancellationToken nên phải tự cắt theo thời hạn
            await probe(timeout.Token).WaitAsync(timeout.Token);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Kiểm tra sẵn sàng: {Dependency} không trả lời.", name);
            return name;
        }
    }
}
