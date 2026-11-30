import { disablePush } from './pushNotifications';
import { useAuthStore } from '@/stores/authStore';

/**
 * Đăng xuất do người dùng chủ động: ngừng nhận thông báo đẩy trên máy này trước, rồi mới bỏ phiên.
 * Phiên tự hết hạn hoặc bị thu hồi thì gọi thẳng `logout` — hết hạn vẫn tiếp tục được báo ca mới.
 */
export async function signOut(): Promise<void> {
  await disablePush();
  useAuthStore.getState().logout();
}
