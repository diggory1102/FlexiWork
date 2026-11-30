using FW.Application.Features.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FW.Infrastructure.Services.Background;

/// <summary>Gửi thông báo đẩy đang xếp hàng và định kỳ hỏi kết quả giao. Lỗi của một lượt chỉ ghi log, không dừng ứng dụng.</summary>
public class PushDeliveryWorker : BackgroundService
{
    private static readonly TimeSpan ReceiptInterval = TimeSpan.FromMinutes(5);

    private readonly IPushQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushDeliveryWorker> _logger;

    public PushDeliveryWorker(IPushQueue queue, IServiceScopeFactory scopes, ILogger<PushDeliveryWorker> logger)
    {
        _queue = queue;
        _scopes = scopes;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(DeliverLoopAsync(stoppingToken), ReceiptLoopAsync(stoppingToken));

    private async Task DeliverLoopAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.ReadAllAsync(stoppingToken))
        {
            await RunAsync(service => service.DeliverAsync(job, stoppingToken), stoppingToken);
        }
    }

    private async Task ReceiptLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ReceiptInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunAsync(service => service.CheckReceiptsAsync(stoppingToken), stoppingToken);
        }
    }

    private async Task RunAsync(Func<IPushDeliveryService, Task> work, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            await work(scope.ServiceProvider.GetRequiredService<IPushDeliveryService>());
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Không xử lý được một lượt thông báo đẩy");
        }
    }
}
