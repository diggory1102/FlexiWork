using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Features.Notifications;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.UnitTests.Fakes;

namespace FW.UnitTests.Notifications;

/// <summary>Đăng ký và hủy mã thiết bị nhận thông báo đẩy.</summary>
public class PushTokenServiceTests
{
    private const string Token = "ExponentPushToken[AbC-123_xyz]";
    private const int UserId = 7;

    private sealed class RecordingTokens : IPushTokenRepository
    {
        public List<(int UserId, string Token, string Stamp, int Keep)> Saved { get; } = new();
        public List<(int UserId, string Token)> Deleted { get; } = new();

        public Task SaveAsync(int userId, string token, string sessionStamp, int keep, CancellationToken cancellationToken = default)
        {
            Saved.Add((userId, token, sessionStamp, keep));
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(int userId, string token, CancellationToken cancellationToken = default)
        {
            Deleted.Add((userId, token));
            return Task.FromResult(false);
        }

        public Task<IReadOnlyList<UserPushToken>> GetByUsersAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushToken>>(Array.Empty<UserPushToken>());

        public Task DeleteByTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private readonly RecordingTokens _tokens = new();

    private PushTokenService Service(int? userId = UserId) =>
        new(_tokens, new FakeCurrentUser(1, RoleNames.Employee) { UserId = userId });

    [Theory]
    [InlineData(Token)]
    [InlineData("ExpoPushToken[abc]")]
    [InlineData("  ExponentPushToken[AbC-123_xyz]  ")]
    public async Task Register_saves_the_token_for_the_signed_in_user_and_session(string token)
    {
        await Service().RegisterAsync(new PushTokenRequest(token), "STAMP");

        Assert.Equal((UserId, token.Trim(), "STAMP", PushTokenService.MaxDevicesPerUser), Assert.Single(_tokens.Saved));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("ExponentPushToken[]")]
    [InlineData("ExponentPushToken[abc")]
    [InlineData("ExponentPushToken[a b]")]
    [InlineData("ExponentPushToken[a]b]")]
    [InlineData("ExponentPushToken[tiếng-việt]")]
    [InlineData("ExponentPushToken[abc]\nExponentPushToken[def]")]
    [InlineData("fcm:APA91bExample")]
    public async Task Register_rejects_anything_that_is_not_an_Expo_token(string? token)
    {
        await Assert.ThrowsAsync<BadRequestException>(() => Service().RegisterAsync(new PushTokenRequest(token), "STAMP"));

        Assert.Empty(_tokens.Saved);
    }

    [Fact]
    public async Task Register_rejects_a_token_longer_than_the_column()
    {
        var tooLong = $"ExponentPushToken[{new string('a', 201)}]";

        await Assert.ThrowsAsync<BadRequestException>(() => Service().RegisterAsync(new PushTokenRequest(tooLong), "STAMP"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Register_needs_the_session_stamp(string? stamp)
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => Service().RegisterAsync(new PushTokenRequest(Token), stamp));

        Assert.Empty(_tokens.Saved);
    }

    [Fact]
    public async Task Register_and_remove_need_a_signed_in_user()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => Service(null).RegisterAsync(new PushTokenRequest(Token), "STAMP"));
        await Assert.ThrowsAsync<UnauthorizedException>(() => Service(null).RemoveAsync(new PushTokenRequest(Token)));

        Assert.Empty(_tokens.Saved);
        Assert.Empty(_tokens.Deleted);
    }

    [Fact]
    public async Task Remove_only_asks_for_the_signed_in_users_token_and_ignores_a_missing_one()
    {
        await Service().RemoveAsync(new PushTokenRequest(Token));

        Assert.Equal((UserId, Token), Assert.Single(_tokens.Deleted));
    }
}
