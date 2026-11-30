using System.Net;
using System.Text;
using System.Text.Json;
using FW.Application.Common.Interfaces;
using FW.Application.Features.Notifications;
using FW.Infrastructure.Services.Push;

namespace FW.UnitTests.Notifications;

/// <summary>Yêu cầu gửi tới Expo Push và cách đọc phản hồi (máy chủ giả).</summary>
public class ExpoPushSenderTests
{
    private sealed class FakeExpo : HttpMessageHandler
    {
        public List<(string Url, JsonElement Body)> Requests { get; } = new();
        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
        /// <summary>Khi hết phản hồi soạn sẵn: nhận hết mọi thông báo.</summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            Requests.Add((request.RequestUri!.ToString(), body));
            if (!Replies.TryDequeue(out var reply))
            {
                var accepted = Enumerable.Range(0, body.GetArrayLength()).Select(i => new { status = "ok", id = $"id-{Requests.Count}-{i}" });
                reply = (HttpStatusCode.OK, JsonSerializer.Serialize(new { data = accepted }));
            }
            return new HttpResponseMessage(reply.Status) { Content = new StringContent(reply.Body, Encoding.UTF8, "application/json") };
        }
    }

    private readonly FakeExpo _expo = new();

    private ExpoPushSender Sender() =>
        new(new HttpClient(_expo) { BaseAddress = new Uri(ExpoPushSender.BaseAddress) }) { RetryDelay = TimeSpan.Zero };

    private static PushMessage Message(int i = 0) => new($"ExponentPushToken[{i}]", "Ca làm mới", "Ca sáng thứ Hai",
        new Dictionary<string, object?> { ["type"] = "schedule_new", ["referenceId"] = null, ["userId"] = 7 });

    [Fact]
    public async Task Send_posts_what_Expo_and_the_Android_channel_expect()
    {
        var tickets = await Sender().SendAsync(new[] { Message() });

        var (url, body) = Assert.Single(_expo.Requests);
        Assert.Equal("https://exp.host/--/api/v2/push/send", url);
        var sent = body[0];
        Assert.Equal(("ExponentPushToken[0]", "Ca làm mới", "Ca sáng thứ Hai"),
            (sent.GetProperty("to").GetString(), sent.GetProperty("title").GetString(), sent.GetProperty("body").GetString()));
        Assert.Equal(("default", "high", "default"),
            (sent.GetProperty("channelId").GetString(), sent.GetProperty("priority").GetString(), sent.GetProperty("sound").GetString()));
        Assert.Equal(7, sent.GetProperty("data").GetProperty("userId").GetInt32());
        Assert.Equal(new PushTicket("ExponentPushToken[0]", "id-1-0", null), Assert.Single(tickets));
    }

    [Fact]
    public async Task Send_splits_into_batches_and_keeps_the_order()
    {
        var tickets = await Sender().SendAsync(Enumerable.Range(0, 205).Select(Message).ToList());

        Assert.Equal(new[] { 100, 100, 5 }, _expo.Requests.Select(r => r.Body.GetArrayLength()));
        Assert.Equal(Enumerable.Range(0, 205).Select(i => $"ExponentPushToken[{i}]"), tickets.Select(t => t.Token));
    }

    [Fact]
    public async Task Send_reports_the_error_code_of_each_rejected_message()
    {
        _expo.Replies.Enqueue((HttpStatusCode.OK, """
            {"data":[
              {"status":"error","message":"not registered","details":{"error":"DeviceNotRegistered"}},
              {"status":"error","message":"something"},
              {"status":"ok","id":"abc"}]}
            """));

        var tickets = await Sender().SendAsync(new[] { Message(0), Message(1), Message(2) });

        Assert.Equal(new string?[] { IPushSender.DeviceNotRegistered, "Unknown", null }, tickets.Select(t => t.Error));
        Assert.Equal("abc", tickets[2].TicketId);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Send_retries_when_Expo_is_overloaded_or_failing(HttpStatusCode status)
    {
        _expo.Replies.Enqueue((status, "{}"));
        _expo.Replies.Enqueue((status, "{}"));

        var tickets = await Sender().SendAsync(new[] { Message() });

        Assert.Equal(3, _expo.Requests.Count);
        Assert.Null(Assert.Single(tickets).Error);
    }

    [Fact]
    public async Task Send_gives_up_after_three_attempts()
    {
        for (var i = 0; i < 3; i++) _expo.Replies.Enqueue((HttpStatusCode.InternalServerError, "{}"));

        await Assert.ThrowsAsync<HttpRequestException>(() => Sender().SendAsync(new[] { Message() }));

        Assert.Equal(3, _expo.Requests.Count);
    }

    [Fact]
    public async Task Send_does_not_retry_a_rejected_request()
    {
        _expo.Replies.Enqueue((HttpStatusCode.BadRequest, """{"errors":[{"code":"VALIDATION_ERROR"}]}"""));

        await Assert.ThrowsAsync<HttpRequestException>(() => Sender().SendAsync(new[] { Message() }));

        Assert.Single(_expo.Requests);
    }

    [Fact]
    public async Task Receipts_are_read_by_ticket_id()
    {
        _expo.Replies.Enqueue((HttpStatusCode.OK, """
            {"data":{
              "a":{"status":"ok"},
              "b":{"status":"error","message":"bad key","details":{"error":"InvalidCredentials"}}}}
            """));

        var receipts = await Sender().GetReceiptsAsync(new[] { "a", "b", "not-ready" });

        var (url, body) = Assert.Single(_expo.Requests);
        Assert.EndsWith("/push/getReceipts", url);
        Assert.Equal(3, body.GetProperty("ids").GetArrayLength());
        Assert.Equal(new[] { new PushReceipt("a", null), new PushReceipt("b", "InvalidCredentials", "bad key") }, receipts);
    }

    [Fact]
    public async Task Publishing_queues_the_phone_push_even_when_the_realtime_channel_fails()
    {
        var queue = new PushQueue();
        var publisher = new PushNotificationPublisher(new FailingPublisher(), queue);
        var notification = new RealtimeNotification("T", "C", "schedule_new", "r", new DateTime(2026, 11, 10));

        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(new[] { 1, 2 }, notification));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await foreach (var job in queue.ReadAllAsync(timeout.Token))
        {
            Assert.Equal(new[] { 1, 2 }, job.UserIds);
            Assert.Equal(("T", "C", "schedule_new", "r"), (job.Title, job.Content, job.Type, job.ReferenceId));
            return;
        }
        Assert.Fail("Không có việc nào trong hàng đợi.");
    }

    private sealed class FailingPublisher : INotificationPublisher
    {
        public Task PublishAsync(IReadOnlyCollection<int> userIds, RealtimeNotification notification, CancellationToken cancellationToken = default) =>
            Task.FromException(new InvalidOperationException("Hub không khả dụng"));
    }
}
