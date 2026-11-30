using FW.Domain.Common;

namespace FW.Domain.Entities;

/// <summary>Một điện thoại nhận thông báo đẩy (bảng user_push_tokens). Mỗi mã chỉ thuộc về người đang đăng nhập trên máy đó.</summary>
public class UserPushToken : BaseEntity<long>
{
    public int UserId { get; set; }

    /// <summary>Mã Expo Push, dạng ExponentPushToken[...].</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Dấu phiên của lần đăng nhập đã đăng ký mã; không còn khớp thì không gửi.</summary>
    public string SessionStamp { get; set; } = string.Empty;

    public DateTime LastRegisteredAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
