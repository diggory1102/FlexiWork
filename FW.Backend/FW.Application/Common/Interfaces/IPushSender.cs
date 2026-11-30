namespace FW.Application.Common.Interfaces;

/// <summary>Một thông báo đẩy tới một điện thoại. <paramref name="Data"/> đi kèm để ứng dụng mở đúng màn hình khi người dùng chạm vào.</summary>
public record PushMessage(string To, string Title, string Body, IReadOnlyDictionary<string, object?> Data);

/// <summary>Phản hồi ngay khi gửi. <paramref name="Error"/> là mã lỗi của dịch vụ đẩy, null khi đã nhận chuyển.</summary>
public record PushTicket(string Token, string? TicketId, string? Error, string? Message = null);

/// <summary>Kết quả giao tới máy, có sau vài phút. <paramref name="Error"/> null khi giao thành công.</summary>
public record PushReceipt(string TicketId, string? Error, string? Message = null);

/// <summary>Gửi thông báo đẩy tới điện thoại kể cả khi ứng dụng đã đóng (cài đặt bằng Expo Push ở FW.Infrastructure).</summary>
public interface IPushSender
{
    /// <summary>Mã lỗi: thiết bị không còn nhận được (gỡ ứng dụng, mã đã bị thu hồi) — nên bỏ mã.</summary>
    public const string DeviceNotRegistered = "DeviceNotRegistered";

    /// <returns>Một phản hồi cho mỗi thông báo, đúng thứ tự.</returns>
    Task<IReadOnlyList<PushTicket>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken cancellationToken = default);

    /// <returns>Kết quả của những mã đã có kết quả.</returns>
    Task<IReadOnlyList<PushReceipt>> GetReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken = default);
}
