using FW.Domain.Entities;
using FW.Infrastructure.Database;
using FW.Infrastructure.Repositories;

namespace FW.IntegrationTests.Notifications;

/// <summary>Mã thiết bị nhận thông báo đẩy trên MySQL thật (bảng user_push_tokens, migration 020).</summary>
[Collection(DatabaseCollection.Name)]
public class PushTokenRepositoryTests
{
    private readonly DatabaseFixture _db;

    public PushTokenRepositoryTests(DatabaseFixture db)
    {
        _db = db;
    }

    private static string NewToken() => $"ExponentPushToken[{Guid.NewGuid():N}]";

    private static async Task<int> NewUserAsync(DbSession s)
    {
        var code = $"P{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var user = new User
        {
            EmployeeCode = code, Email = $"{code.ToLowerInvariant()}@test.flexiwork.vn", PasswordHash = "x",
            FullName = $"Người nhận {code}", BranchId = 1
        };
        await new UserRepository(s).AddAsync(user);
        return user.Id;
    }

    [SkippableFact]
    public async Task Saving_the_same_device_again_keeps_one_row_with_the_new_session()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var user = await NewUserAsync(s);
        var token = NewToken();

        await repository.SaveAsync(user, token, "OLD", 10);
        await repository.SaveAsync(user, token, "NEW", 10);

        var row = Assert.Single(await repository.GetByUsersAsync(new[] { user }));
        Assert.Equal((user, token, "NEW"), (row.UserId, row.Token, row.SessionStamp));
    }

    [SkippableFact]
    public async Task A_shared_phone_belongs_to_whoever_signed_in_last_and_only_they_can_remove_it()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var first = await NewUserAsync(s);
        var second = await NewUserAsync(s);
        var token = NewToken();

        await repository.SaveAsync(first, token, "A", 10);
        await repository.SaveAsync(second, token, "B", 10);

        Assert.Empty(await repository.GetByUsersAsync(new[] { first }));
        Assert.False(await repository.DeleteAsync(first, token));
        Assert.Equal(second, Assert.Single(await repository.GetByUsersAsync(new[] { first, second })).UserId);

        Assert.True(await repository.DeleteAsync(second, token));
        Assert.Empty(await repository.GetByUsersAsync(new[] { second }));
        Assert.False(await repository.DeleteAsync(second, token));
    }

    [SkippableFact]
    public async Task Only_the_latest_devices_are_kept_and_others_users_are_untouched()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var user = await NewUserAsync(s);
        var other = await NewUserAsync(s);
        var otherToken = NewToken();
        await repository.SaveAsync(other, otherToken, "S", 2);
        var tokens = new[] { NewToken(), NewToken(), NewToken() };

        // Lưu liên tiếp trong cùng một giây: thiết bị cũ nhất (mã đầu tiên) bị bỏ
        foreach (var token in tokens) await repository.SaveAsync(user, token, "S", 2);

        Assert.Equal(tokens[1..], (await repository.GetByUsersAsync(new[] { user })).Select(t => t.Token));
        Assert.Equal(otherToken, Assert.Single(await repository.GetByUsersAsync(new[] { other })).Token);
    }

    [SkippableFact]
    public async Task The_device_being_registered_is_never_the_one_dropped()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var user = await NewUserAsync(s);
        var moved = NewToken();
        var owner = await NewUserAsync(s);
        await repository.SaveAsync(owner, moved, "S", 1); // mã cũ nhất theo id
        await repository.SaveAsync(user, NewToken(), "S", 1);

        await repository.SaveAsync(user, moved, "S", 1);

        Assert.Equal(moved, Assert.Single(await repository.GetByUsersAsync(new[] { user })).Token);
    }

    [SkippableFact]
    public async Task Dead_tokens_are_removed_whoever_owns_them()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var first = await NewUserAsync(s);
        var second = await NewUserAsync(s);
        var (deadA, deadB, alive) = (NewToken(), NewToken(), NewToken());
        await repository.SaveAsync(first, deadA, "S", 10);
        await repository.SaveAsync(second, deadB, "S", 10);
        await repository.SaveAsync(second, alive, "S", 10);

        await repository.DeleteByTokensAsync(Array.Empty<string>());
        await repository.DeleteByTokensAsync(new[] { deadA, deadB, NewToken() });

        Assert.Equal(alive, Assert.Single(await repository.GetByUsersAsync(new[] { first, second })).Token);
    }

    [SkippableFact]
    public async Task Deleting_a_user_removes_their_devices_and_an_empty_list_reads_nothing()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var repository = new PushTokenRepository(s);
        var user = await NewUserAsync(s);
        await repository.SaveAsync(user, NewToken(), "S", 10);

        Assert.Empty(await repository.GetByUsersAsync(Array.Empty<int>()));

        var connection = await s.GetConnectionAsync(CancellationToken.None);
        await Dapper.SqlMapper.ExecuteAsync(connection, "DELETE FROM `users` WHERE `id` = @user", new { user });
        Assert.Empty(await repository.GetByUsersAsync(new[] { user }));
    }
}
