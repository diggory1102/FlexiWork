import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { env } from '@/config/env';
import { syncSession } from '@/services/session';
import { useAuthStore } from '@/stores/authStore';

/** Thời gian chờ trước mỗi lần thử kết nối lại (ms); hết danh sách thì giữ mức cuối chứ không bỏ cuộc. */
const RETRY_DELAYS_MS = [0, 2_000, 5_000, 10_000, 30_000];
/** Máy chủ vừa chủ động ngắt: chờ một nhịp để phiên mới kịp được lưu (khi chính thiết bị này vừa đổi mật khẩu). */
const RECHECK_AFTER_CLOSE_MS = 3_000;

const retryDelay = (attempt: number) => RETRY_DELAYS_MS[Math.min(attempt, RETRY_DELAYS_MS.length - 1)];

/**
 * Tạo kết nối SignalR tới một Hub của backend (ví dụ: "notifications", "chat").
 * Token JWT được gửi qua query string access_token (backend đã hỗ trợ cho đường dẫn /hubs).
 */
export function createHubConnection(hubName: string): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(`${env.hubBaseUrl}/${hubName}`, {
      accessTokenFactory: () => useAuthStore.getState().accessToken ?? '',
    })
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: ({ previousRetryCount }) => {
        // Phiên hết hạn / bị thu hồi thì đăng xuất, nơi dùng kết nối sẽ dừng vòng thử lại
        void syncSession();
        return retryDelay(previousRetryCount);
      },
    })
    .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Warning)
    .build();
}

/**
 * Mở kết nối và giữ nó sống cho tới khi gọi hàm trả về: lần mở đầu thất bại, mất mạng lâu hay máy chủ chủ động ngắt
 * đều được thử lại. `onRestored` chạy mỗi khi nối lại được, để nạp phần dữ liệu đã lỡ.
 */
export function keepConnected(connection: HubConnection, onRestored: () => void): () => void {
  let stopped = false;
  let interrupted = false;
  let failures = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;

  const schedule = (task: () => void, delay: number) => {
    clearTimeout(timer);
    timer = setTimeout(task, delay);
  };

  const connect = async () => {
    if (stopped || connection.state !== HubConnectionState.Disconnected) return;
    try {
      await connection.start();
      failures = 0;
      if (interrupted) onRestored();
      interrupted = false;
    } catch {
      // withAutomaticReconnect không áp dụng cho lần start thất bại → tự thử lại
      if (stopped) return;
      interrupted = true;
      void syncSession();
      schedule(() => void connect(), retryDelay(++failures));
    }
  };

  connection.onreconnected(onRestored);
  // Chỉ tới đây khi máy chủ chủ động ngắt (thu hồi phiên): kiểm tra phiên trước, còn hợp lệ mới nối lại
  connection.onclose(() => {
    if (stopped) return;
    interrupted = true;
    schedule(() => void syncSession({ force: true }).then(connect), RECHECK_AFTER_CLOSE_MS);
  });
  // Trì hoãn một nhịp: React StrictMode (dev) gỡ rồi gắn lại ngay, tránh hủy kết nối đang thương lượng
  schedule(() => void connect(), 50);

  return () => {
    stopped = true;
    clearTimeout(timer);
    void connection.stop();
  };
}
