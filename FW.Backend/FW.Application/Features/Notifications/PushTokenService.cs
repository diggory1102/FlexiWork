using System.Text.RegularExpressions;
using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;

namespace FW.Application.Features.Notifications;

/// <summary>Mã Expo Push của điện thoại đang đăng nhập.</summary>
public record PushTokenRequest(string? Token);

public interface IPushTokenService
{
    /// <summary>Đăng ký điện thoại này nhận thông báo đẩy cho người đang đăng nhập (gọi lại không lỗi).</summary>
    /// <param name="sessionStamp">Dấu phiên trong token đăng nhập của request.</param>
    Task RegisterAsync(PushTokenRequest request, string? sessionStamp, CancellationToken cancellationToken = default);

    /// <summary>Ngừng gửi tới điện thoại này (khi đăng xuất). Mã không còn hoặc đã thuộc người khác thì bỏ qua.</summary>
    Task RemoveAsync(PushTokenRequest request, CancellationToken cancellationToken = default);
}

public partial class PushTokenService : IPushTokenService
{
    /// <summary>Số thiết bị tối đa mỗi người; vượt thì bỏ thiết bị lâu không đăng ký lại nhất.</summary>
    public const int MaxDevicesPerUser = 10;

    private readonly IPushTokenRepository _tokens;
    private readonly ICurrentUserService _currentUser;

    public PushTokenService(IPushTokenRepository tokens, ICurrentUserService currentUser)
    {
        _tokens = tokens;
        _currentUser = currentUser;
    }

    private int CurrentUserId => _currentUser.UserId ?? throw new UnauthorizedException();

    // Chỉ ký tự ASCII in được, không có khoảng trắng hay ngoặc vuông ở giữa; dài tối đa vừa cột VARCHAR(255)
    [GeneratedRegex(@"^Expo(nent)?PushToken\[[\x21-\x5A\x5C\x5E-\x7E]{1,200}\]\z")]
    private static partial Regex ExpoTokenRegex();

    public async Task RegisterAsync(PushTokenRequest request, string? sessionStamp, CancellationToken cancellationToken = default)
    {
        var userId = CurrentUserId;
        if (string.IsNullOrEmpty(sessionStamp)) throw new UnauthorizedException();
        await _tokens.SaveAsync(userId, Validate(request), sessionStamp, MaxDevicesPerUser, cancellationToken);
    }

    public async Task RemoveAsync(PushTokenRequest request, CancellationToken cancellationToken = default)
    {
        var userId = CurrentUserId;
        await _tokens.DeleteAsync(userId, Validate(request), cancellationToken);
    }

    private static string Validate(PushTokenRequest request)
    {
        var token = request.Token?.Trim() ?? string.Empty;
        return ExpoTokenRegex().IsMatch(token) ? token : throw new BadRequestException("Mã thiết bị nhận thông báo không hợp lệ.");
    }
}
