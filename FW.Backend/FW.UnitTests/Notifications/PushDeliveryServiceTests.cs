using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Features.Auth;
using FW.Application.Features.Notifications;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.UnitTests.Fakes;
using Microsoft.Extensions.Logging;

namespace FW.UnitTests.Notifications;

/// <summary>Chọn điện thoại để đẩy thông báo, xử lý phản hồi và kết quả giao.</summary>
public class PushDeliveryServiceTests
{
    private sealed class MemoryTokens : IPushTokenRepository
    {
        public List<UserPushToken> Rows { get; } = new();

        public Task SaveAsync(int userId, string token, string sessionStamp, int keep, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int userId, string token, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<UserPushToken>> GetByUsersAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushToken>>(Rows.Where(r => userIds.Contains(r.UserId)).ToList());

        public Task DeleteByTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default)
        {
            Rows.RemoveAll(r => tokens.Contains(r.Token));
            return Task.CompletedTask;
        }
    }

    private sealed class ScriptedSender : IPushSender
    {
        public List<PushMessage> Sent { get; } = new();
        public List<string> Asked { get; } = new();
        /// <summary>Mã thiết bị → mã lỗi trả ngay khi gửi.</summary>
        public Dictionary<string, string> TicketErrors { get; } = new();
        /// <summary>Mã lượt gửi → mã lỗi trong kết quả giao.</summary>
        public Dictionary<string, string> ReceiptErrors { get; } = new();

        public Task<IReadOnlyList<PushTicket>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken cancellationToken = default)
        {
            Sent.AddRange(messages);
            return Task.FromResult<IReadOnlyList<PushTicket>>(messages.Select(m => TicketErrors.TryGetValue(m.To, out var error)
                ? new PushTicket(m.To, null, error, $"\"{m.To}\" is not a registered push notification recipient")
                : new PushTicket(m.To, "ticket-" + m.To, null)).ToList());
        }

        public Task<IReadOnlyList<PushReceipt>> GetReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken = default)
        {
            Asked.AddRange(ticketIds);
            return Task.FromResult<IReadOnlyList<PushReceipt>>(
                ticketIds.Select(id => new PushReceipt(id, ReceiptErrors.GetValueOrDefault(id))).ToList());
        }
    }

    private sealed class RecordingLogger : ILogger<PushDeliveryService>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }

    private readonly FakeClock _clock = new();
    private readonly FakeUserRepository _users = new();
    private readonly MemoryTokens _tokens = new();
    private readonly ScriptedSender _sender = new();
    private readonly RecordingLogger _logger = new();
    private readonly PendingPushReceipts _pending = new();
    private readonly SessionStampService _sessions;
    private readonly PushDeliveryService _service;

    public PushDeliveryServiceTests()
    {
        _sessions = new SessionStampService(_users, new FakeCache(_clock), _clock, new LiveSessionRegistry());
        _service = new PushDeliveryService(_tokens, _sessions, _sender, _pending, _clock, _logger);
    }

    private User AddUser() => _users.Add(new User
    {
        EmployeeCode = "EMP" + (_users.Users.Count + 1), Email = $"u{_users.Users.Count + 1}@flexiwork.vn", FullName = "Nhân viên",
        BranchId = 1, Status = UserStatus.Active
    }, RoleNames.Employee);

    /// <summary>Đăng ký một điện thoại bằng phiên đang hiệu lực của người dùng.</summary>
    private string AddPhone(User user, string name)
    {
        var token = $"ExponentPushToken[{name}]";
        _tokens.Rows.Add(new UserPushToken { UserId = user.Id, Token = token, SessionStamp = SessionStampService.StampOf(user, _users.Roles[user.Id]) });
        return token;
    }

    private static PushJob Job(params User[] users) =>
        new(users.Select(u => u.Id).ToArray(), "Lịch làm việc mới", "Mở mục Lịch ca để xem.", NotificationType.ScheduleNew, "2026-11-16");

    private async Task CheckReceiptsAfter(TimeSpan wait)
    {
        _clock.Advance(wait);
        await _service.CheckReceiptsAsync();
    }

    [Fact]
    public async Task Every_phone_of_every_recipient_gets_the_notification_with_where_to_open_it()
    {
        var (an, binh, other) = (AddUser(), AddUser(), AddUser());
        var phones = new[] { AddPhone(an, "an-1"), AddPhone(an, "an-2"), AddPhone(binh, "binh") };
        AddPhone(other, "other");

        await _service.DeliverAsync(Job(an, binh));

        Assert.Equal(phones, _sender.Sent.Select(m => m.To));
        var first = _sender.Sent[0];
        Assert.Equal(("Lịch làm việc mới", "Mở mục Lịch ca để xem."), (first.Title, first.Body));
        Assert.Equal((NotificationType.ScheduleNew, "2026-11-16", an.Id),
            ((string)first.Data["type"]!, (string)first.Data["referenceId"]!, (int)first.Data["userId"]!));
        Assert.Equal(binh.Id, _sender.Sent[2].Data["userId"]);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("locked")]
    [InlineData("branch")]
    [InlineData("role")]
    public async Task A_phone_holding_a_revoked_session_gets_nothing(string change)
    {
        var (changed, same) = (AddUser(), AddUser());
        AddPhone(changed, "changed");
        var kept = AddPhone(same, "same");
        switch (change)
        {
            case "password": _sessions.MarkPasswordChanged(changed); break;
            case "locked": changed.Status = UserStatus.Suspended; break;
            case "branch": changed.BranchId = 2; break;
            default: _users.Roles[changed.Id] = new List<string> { RoleNames.Manager }; break;
        }

        await _service.DeliverAsync(Job(changed, same));

        Assert.Equal(kept, Assert.Single(_sender.Sent).To);
        Assert.Equal(2, _tokens.Rows.Count); // giữ mã: đăng nhập lại là đăng ký lại
    }

    [Fact]
    public async Task Nothing_is_sent_when_no_recipient_has_a_phone()
    {
        await _service.DeliverAsync(Job(AddUser()));

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task A_phone_rejected_on_sending_is_forgotten_and_other_errors_keep_it()
    {
        var user = AddUser();
        var gone = AddPhone(user, "gone");
        var busy = AddPhone(user, "busy");
        var fine = AddPhone(user, "fine");
        _sender.TicketErrors[gone] = IPushSender.DeviceNotRegistered;
        _sender.TicketErrors[busy] = "MessageRateExceeded";

        await _service.DeliverAsync(Job(user));

        Assert.Equal(new[] { busy, fine }, _tokens.Rows.Select(r => r.Token));
        var warning = Assert.Single(_logger.Lines, l => l.Level == LogLevel.Warning);
        Assert.Contains("MessageRateExceeded", warning.Message);
    }

    [Fact]
    public async Task Device_tokens_never_reach_the_log()
    {
        var user = AddUser();
        var phone = AddPhone(user, "secret-token");
        _sender.TicketErrors[phone] = "InvalidCredentials";

        await _service.DeliverAsync(Job(user));

        Assert.NotEmpty(_logger.Lines);
        Assert.DoesNotContain(_logger.Lines, l => l.Message.Contains("secret-token"));
    }

    [Fact]
    public async Task Receipts_are_asked_only_after_the_delay_and_only_once()
    {
        var user = AddUser();
        var phone = AddPhone(user, "p");
        await _service.DeliverAsync(Job(user));

        await CheckReceiptsAfter(PushDeliveryService.ReceiptDelay - TimeSpan.FromSeconds(1));
        Assert.Empty(_sender.Asked);

        await CheckReceiptsAfter(TimeSpan.FromSeconds(1));
        await CheckReceiptsAfter(TimeSpan.FromHours(1));

        Assert.Equal("ticket-" + phone, Assert.Single(_sender.Asked));
        Assert.Single(_tokens.Rows);
    }

    [Fact]
    public async Task A_phone_reported_gone_by_the_receipt_is_forgotten()
    {
        var user = AddUser();
        var gone = AddPhone(user, "gone");
        var fine = AddPhone(user, "fine");
        _sender.ReceiptErrors["ticket-" + gone] = IPushSender.DeviceNotRegistered;
        await _service.DeliverAsync(Job(user));

        await CheckReceiptsAfter(PushDeliveryService.ReceiptDelay);

        Assert.Equal(fine, Assert.Single(_tokens.Rows).Token);
    }

    [Fact]
    public void Pending_receipts_are_capped_and_taken_in_batches()
    {
        var pending = new PendingPushReceipts();
        var sentAt = _clock.UtcNow;
        for (var i = 0; i < PendingPushReceipts.Capacity + 5; i++) pending.Add($"t{i}", $"d{i}", sentAt);

        var first = pending.TakeSentBefore(sentAt, 1000);
        var rest = pending.TakeSentBefore(sentAt, PendingPushReceipts.Capacity);

        Assert.Equal(1000, first.Count);
        Assert.False(first.ContainsKey("t4")); // 5 lượt cũ nhất đã bị bỏ
        Assert.True(first.ContainsKey("t5"));
        Assert.Equal(PendingPushReceipts.Capacity - 1000, rest.Count);
    }
}
