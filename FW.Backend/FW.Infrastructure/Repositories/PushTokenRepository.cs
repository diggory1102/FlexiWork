using FW.Application.Common.Interfaces.Persistence;
using FW.Domain.Entities;
using FW.Infrastructure.Database;

namespace FW.Infrastructure.Repositories;

public class PushTokenRepository : BaseRepository<UserPushToken, long>, IPushTokenRepository
{
    public PushTokenRepository(DbSession session) : base(session)
    {
    }

    protected override string TableName => "user_push_tokens";

    public async Task SaveAsync(int userId, string token, string sessionStamp, int keep, CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(
            """
            INSERT INTO `user_push_tokens` (`user_id`, `token`, `session_stamp`) VALUES (@UserId, @Token, @SessionStamp)
            ON DUPLICATE KEY UPDATE `user_id` = @UserId, `session_stamp` = @SessionStamp, `last_registered_at` = CURRENT_TIMESTAMP
            """,
            new { UserId = userId, Token = token, SessionStamp = sessionStamp }, cancellationToken);

        // Bảng con lồng thêm một lớp vì MySQL không cho đọc trực tiếp bảng đang xóa. Mã vừa lưu luôn được giữ.
        await ExecuteAsync(
            """
            DELETE FROM `user_push_tokens` WHERE `user_id` = @UserId AND `id` NOT IN (
                SELECT `id` FROM (
                    SELECT `id` FROM `user_push_tokens` WHERE `user_id` = @UserId
                    ORDER BY (`token` = @Token) DESC, `last_registered_at` DESC, `id` DESC LIMIT @Keep
                ) AS `kept`)
            """,
            new { UserId = userId, Token = token, Keep = keep }, cancellationToken);
    }

    public async Task<bool> DeleteAsync(int userId, string token, CancellationToken cancellationToken = default) =>
        await ExecuteAsync("DELETE FROM `user_push_tokens` WHERE `user_id` = @UserId AND `token` = @Token",
            new { UserId = userId, Token = token }, cancellationToken) > 0;

    public async Task<IReadOnlyList<UserPushToken>> GetByUsersAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return Array.Empty<UserPushToken>();
        return await QueryAsync<UserPushToken>($"{SelectFrom} WHERE `user_id` IN @UserIds ORDER BY `user_id`, `id`",
            new { UserIds = userIds }, cancellationToken);
    }

    public async Task DeleteByTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default)
    {
        if (tokens.Count == 0) return;
        await ExecuteAsync("DELETE FROM `user_push_tokens` WHERE `token` IN @Tokens", new { Tokens = tokens }, cancellationToken);
    }
}
