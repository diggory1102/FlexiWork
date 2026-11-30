using FW.Domain.Entities;

namespace FW.Application.Common.Interfaces.Persistence;

public interface IPushTokenRepository
{
    /// <summary>
    /// Lưu mã của thiết bị cho một người. Mã đã có (kể cả của người khác từng đăng nhập trên máy đó) được chuyển sang người này;
    /// mỗi người chỉ giữ <paramref name="keep"/> thiết bị đăng ký gần nhất.
    /// </summary>
    Task SaveAsync(int userId, string token, string sessionStamp, int keep, CancellationToken cancellationToken = default);

    /// <returns>false nếu mã không tồn tại hoặc không thuộc người này.</returns>
    Task<bool> DeleteAsync(int userId, string token, CancellationToken cancellationToken = default);

    /// <summary>Các thiết bị đã đăng ký của những người này.</summary>
    Task<IReadOnlyList<UserPushToken>> GetByUsersAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);

    /// <summary>Bỏ các mã mà dịch vụ đẩy báo không còn dùng được.</summary>
    Task DeleteByTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default);
}
