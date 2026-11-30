using System.Text.RegularExpressions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Features.Auth;
using Microsoft.Extensions.Logging;

namespace FW.Application.Features.Notifications;

/// <summary>Các lượt gửi đã được nhận, chờ hỏi lại xem có tới máy không. Giữ trong bộ nhớ.</summary>
public class PendingPushReceipts
{
    public const int Capacity = 5000;

    private readonly Queue<(string TicketId, string Token, DateTime SentAtUtc)> _items = new();

    public void Add(string ticketId, string token, DateTime sentAtUtc)
    {
        lock (_items)
        {
            _items.Enqueue((ticketId, token, sentAtUtc));
            while (_items.Count > Capacity) _items.Dequeue();
        }
    }

    /// <summary>Lấy ra (và bỏ khỏi danh sách) tối đa <paramref name="max"/> lượt gửi từ thời điểm này trở về trước.</summary>
    /// <returns>Mã lượt gửi → mã thiết bị.</returns>
    public IReadOnlyDictionary<string, string> TakeSentBefore(DateTime utc, int max)
    {
        var taken = new Dictionary<string, string>();
        lock (_items)
        {
            while (taken.Count < max && _items.TryPeek(out var item) && item.SentAtUtc <= utc)
            {
                _items.Dequeue();
                taken[item.TicketId] = item.Token;
            }
        }
        return taken;
    }
}

public interface IPushDeliveryService
{
    /// <summary>Gửi một thông báo tới mọi điện thoại còn phiên hợp lệ của những người nhận.</summary>
    Task DeliverAsync(PushJob job, CancellationToken cancellationToken = default);

    /// <summary>Hỏi kết quả các lượt gửi đã đủ lâu; bỏ mã của thiết bị không còn nhận được.</summary>
    Task CheckReceiptsAsync(CancellationToken cancellationToken = default);
}

public partial class PushDeliveryService : IPushDeliveryService
{
    /// <summary>Dịch vụ đẩy cần chừng này thời gian mới có kết quả giao.</summary>
    public static readonly TimeSpan ReceiptDelay = TimeSpan.FromMinutes(15);

    private const int ReceiptBatchSize = 1000;

    private readonly IPushTokenRepository _tokens;
    private readonly ISessionStampService _sessions;
    private readonly IPushSender _sender;
    private readonly PendingPushReceipts _pending;
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<PushDeliveryService> _logger;

    public PushDeliveryService(IPushTokenRepository tokens, ISessionStampService sessions, IPushSender sender, PendingPushReceipts pending,
        IDateTimeProvider clock, ILogger<PushDeliveryService> logger)
    {
        _tokens = tokens;
        _sessions = sessions;
        _sender = sender;
        _pending = pending;
        _clock = clock;
        _logger = logger;
    }

    public async Task DeliverAsync(PushJob job, CancellationToken cancellationToken = default)
    {
        var messages = new List<PushMessage>();
        foreach (var device in await _tokens.GetByUsersAsync(job.UserIds, cancellationToken))
        {
            // Đổi mật khẩu, khóa tài khoản, đổi chi nhánh / vai trò: máy giữ phiên cũ không được nhận nữa
            if (!await _sessions.IsCurrentAsync(device.UserId, device.SessionStamp, cancellationToken)) continue;
            messages.Add(new PushMessage(device.Token, job.Title, job.Content, new Dictionary<string, object?>
            {
                ["type"] = job.Type, ["referenceId"] = job.ReferenceId, ["userId"] = device.UserId
            }));
        }
        if (messages.Count == 0) return;

        var tickets = await _sender.SendAsync(messages, cancellationToken);
        var now = _clock.UtcNow;
        foreach (var ticket in tickets)
        {
            if (ticket.Error is null && ticket.TicketId is not null) _pending.Add(ticket.TicketId, ticket.Token, now);
        }

        LogFailures(tickets.Where(t => t.Error is not null).Select(t => (t.Error!, t.Message)));
        await RemoveDeadAsync(tickets.Where(t => t.Error == IPushSender.DeviceNotRegistered).Select(t => t.Token).ToList(), cancellationToken);
    }

    public async Task CheckReceiptsAsync(CancellationToken cancellationToken = default)
    {
        var due = _pending.TakeSentBefore(_clock.UtcNow - ReceiptDelay, ReceiptBatchSize);
        if (due.Count == 0) return;

        var receipts = await _sender.GetReceiptsAsync(due.Keys.ToList(), cancellationToken);
        LogFailures(receipts.Where(r => r.Error is not null).Select(r => (r.Error!, r.Message)));
        await RemoveDeadAsync(
            receipts.Where(r => r.Error == IPushSender.DeviceNotRegistered && due.ContainsKey(r.TicketId)).Select(r => due[r.TicketId]).ToList(),
            cancellationToken);
    }

    private async Task RemoveDeadAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken)
    {
        if (tokens.Count > 0) await _tokens.DeleteByTokensAsync(tokens, cancellationToken);
    }

    // Không ghi mã thiết bị ra log. Lỗi cấu hình (VD InvalidCredentials: sai khóa FCM) chỉ lộ ra ở đây.
    private void LogFailures(IEnumerable<(string Error, string? Message)> failures)
    {
        foreach (var group in failures.GroupBy(f => f.Error))
        {
            if (group.Key == IPushSender.DeviceNotRegistered)
            {
                _logger.LogInformation("Bỏ {Count} thiết bị không còn nhận thông báo đẩy", group.Count());
                continue;
            }
            var detail = TokenInText().Replace(group.First().Message ?? string.Empty, "ExponentPushToken[…]");
            _logger.LogWarning("Không đẩy được {Count} thông báo: {Error} — {Detail}", group.Count(), group.Key, detail);
        }
    }

    [GeneratedRegex(@"Expo(nent)?PushToken\[[^\]]*\]")]
    private static partial Regex TokenInText();
}
