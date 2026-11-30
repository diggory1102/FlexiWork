using System.Threading.Channels;
using FW.Application.Common.Interfaces;

namespace FW.Application.Features.Notifications;

/// <summary>Một thông báo cần đẩy tới điện thoại của những người này.</summary>
public record PushJob(IReadOnlyCollection<int> UserIds, string Title, string Content, string Type, string? ReferenceId);

/// <summary>
/// Hàng đợi trong bộ nhớ giữa nghiệp vụ và tác vụ nền gửi thông báo đẩy, để công bố lịch hay duyệt đơn không phải chờ dịch vụ ngoài.
/// Máy chủ khởi động lại thì phần chưa gửi bị bỏ; thông báo vẫn nằm trong CSDL.
/// </summary>
public interface IPushQueue
{
    void Enqueue(PushJob job);

    IAsyncEnumerable<PushJob> ReadAllAsync(CancellationToken cancellationToken);
}

public class PushQueue : IPushQueue
{
    /// <summary>Đầy thì bỏ việc cũ nhất — không để dịch vụ đẩy bị treo làm bộ nhớ tăng mãi.</summary>
    public const int Capacity = 1000;

    private readonly Channel<PushJob> _channel =
        Channel.CreateBounded<PushJob>(new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest });

    public void Enqueue(PushJob job) => _channel.Writer.TryWrite(job);

    public IAsyncEnumerable<PushJob> ReadAllAsync(CancellationToken cancellationToken) => _channel.Reader.ReadAllAsync(cancellationToken);
}

/// <summary>Đẩy mỗi thông báo theo hai đường: tới điện thoại (xếp hàng) và tức thì tới ứng dụng đang mở (SignalR).</summary>
public class PushNotificationPublisher : INotificationPublisher
{
    private readonly INotificationPublisher _realtime;
    private readonly IPushQueue _queue;

    public PushNotificationPublisher(INotificationPublisher realtime, IPushQueue queue)
    {
        _realtime = realtime;
        _queue = queue;
    }

    public Task PublishAsync(IReadOnlyCollection<int> userIds, RealtimeNotification notification, CancellationToken cancellationToken = default)
    {
        // Xếp hàng trước: đường thời gian thực có lỗi thì điện thoại vẫn được báo
        _queue.Enqueue(new PushJob(userIds, notification.Title, notification.Content, notification.Type, notification.ReferenceId));
        return _realtime.PublishAsync(userIds, notification, cancellationToken);
    }
}
