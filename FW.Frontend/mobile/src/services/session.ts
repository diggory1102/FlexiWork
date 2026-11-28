import { authApi } from './authApi';
import { useAuthStore } from '@/stores/authStore';

/** Không gọi /auth/me quá dày khi người dùng chuyển qua lại giữa các ứng dụng hoặc đang kết nối lại. */
const REFRESH_INTERVAL_MS = 60_000;
let lastSync = 0;

/**
 * Kiểm tra phiên đang đăng nhập:
 * - Token hết hạn → đăng xuất.
 * - Còn hạn → đồng bộ thông tin người dùng (/auth/me). Phiên bị thu hồi thì máy chủ trả 401 và interceptor đăng xuất;
 *   lỗi mạng thì giữ nguyên phiên.
 * `force` bỏ qua khoảng chờ, dùng khi có dấu hiệu phiên vừa bị thu hồi.
 */
export async function syncSession({ force = false } = {}): Promise<void> {
  const { accessToken, isSessionValid, logout } = useAuthStore.getState();
  if (!accessToken) return;
  if (!isSessionValid()) return logout();
  if (!force && Date.now() - lastSync < REFRESH_INTERVAL_MS) return;

  lastSync = Date.now();
  try {
    const { data } = await authApi.me();
    // Trong lúc chờ, người dùng có thể đã đăng nhập tài khoản khác → bỏ kết quả cũ
    const current = useAuthStore.getState();
    if (current.accessToken === accessToken) current.updateUser(data);
  } catch {
    // 401 đã được interceptor xử lý. Chưa hỏi được máy chủ (mất mạng) thì không tính vào khoảng chờ, để lần sau hỏi lại ngay
    lastSync = 0;
  }
}
