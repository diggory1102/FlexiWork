using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FW.Application.Common.Interfaces;

namespace FW.Infrastructure.Services.Push;

/// <summary>
/// Gửi thông báo đẩy qua Expo Push (https://docs.expo.dev/push-notifications/sending-notifications/). Expo chuyển tiếp tới FCM
/// bằng khóa đã nạp trên tài khoản Expo của dự án nên backend không giữ khóa nào.
/// </summary>
public class ExpoPushSender : IPushSender
{
    public const string BaseAddress = "https://exp.host/--/api/v2/push/";

    /// <summary>Trùng tên kênh thông báo ứng dụng Android tạo.</summary>
    public const string AndroidChannel = "default";

    /// <summary>Giới hạn số thông báo mỗi yêu cầu của Expo.</summary>
    public const int BatchSize = 100;

    private const int MaxAttempts = 3;

    private readonly HttpClient _http;

    public ExpoPushSender(HttpClient http)
    {
        _http = http;
    }

    /// <summary>Thời gian chờ trước lần thử lại đầu tiên, lần sau gấp ba.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<PushTicket>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken cancellationToken = default)
    {
        var tickets = new List<PushTicket>(messages.Count);
        foreach (var batch in messages.Chunk(BatchSize))
        {
            var body = batch.Select(m => new
            {
                to = m.To, title = m.Title, body = m.Body, data = m.Data, sound = "default", priority = "high", channelId = AndroidChannel
            }).ToArray();
            using var response = await PostAsync("send", body, cancellationToken);
            var data = response.RootElement.GetProperty("data");
            if (data.GetArrayLength() != batch.Length) throw new HttpRequestException("Dịch vụ đẩy trả số phản hồi không khớp số thông báo đã gửi.");
            tickets.AddRange(batch.Zip(data.EnumerateArray(),
                (message, item) => new PushTicket(message.To, Text(item, "id"), ErrorOf(item), Text(item, "message"))));
        }
        return tickets;
    }

    public async Task<IReadOnlyList<PushReceipt>> GetReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken = default)
    {
        using var response = await PostAsync("getReceipts", new { ids = ticketIds }, cancellationToken);
        return response.RootElement.GetProperty("data").EnumerateObject()
            .Select(p => new PushReceipt(p.Name, ErrorOf(p.Value), Text(p.Value, "message"))).ToList();
    }

    /// <summary>Chỉ thử lại khi Expo báo quá tải hoặc lỗi máy chủ; hết giờ chờ thì không, để tránh một thông báo hiện hai lần.</summary>
    private async Task<JsonDocument> PostAsync(string path, object body, CancellationToken cancellationToken)
    {
        var delay = RetryDelay;
        for (var attempt = 1; ; attempt++)
        {
            using var response = await _http.PostAsJsonAsync(path, body, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            var retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!retryable || attempt == MaxAttempts)
            {
                throw new HttpRequestException($"Dịch vụ đẩy trả mã {(int)response.StatusCode}.", null, response.StatusCode);
            }
            await Task.Delay(delay, cancellationToken);
            delay *= 3;
        }
    }

    private static string? ErrorOf(JsonElement item)
    {
        if (Text(item, "status") == "ok") return null;
        return item.TryGetProperty("details", out var details) && Text(details, "error") is { } code ? code : "Unknown";
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
