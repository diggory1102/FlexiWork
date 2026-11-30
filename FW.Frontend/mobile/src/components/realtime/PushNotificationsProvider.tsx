import { useEffect, useState } from 'react';
import { AppState } from 'react-native';
import { router } from 'expo-router';
import { notificationTarget } from '@/modules/notifications/notificationUi';
import { pushLibrary, readPushData, registerForPush, type PushData } from '@/services/pushNotifications';
import { useAuthStore } from '@/stores/authStore';
import { useNotificationStore } from '@/stores/notificationStore';

/**
 * Đăng ký máy nhận thông báo đẩy cho người đang đăng nhập và mở đúng màn hình khi người dùng chạm vào thông báo
 * (kể cả khi chạm lúc ứng dụng đã đóng). Không vẽ gì — đặt một lần trong layout gốc.
 */
export function PushNotificationsProvider() {
  const token = useAuthStore((s) => s.accessToken);
  const userId = useAuthStore((s) => s.user?.id);
  const ready = useAuthStore((s) => !!s.user && !s.user.mustChangePassword);
  const [tapped, setTapped] = useState<PushData | null>(null);

  useEffect(() => {
    const notifications = pushLibrary();
    if (!notifications) return;

    const open = (response: ReturnType<typeof notifications.getLastNotificationResponse>) => {
      if (!response) return;
      const data = readPushData(response.notification.request.content.data);
      if (data) setTapped(data);
      notifications.clearLastNotificationResponse(); // không mở lại ở lần khởi động sau
    };
    open(notifications.getLastNotificationResponse()); // ứng dụng được mở bằng chính thông báo đó
    const onTap = notifications.addNotificationResponseReceivedListener(open);
    // Thông báo tới lúc đang mở app: cập nhật số chưa đọc phòng khi kết nối thời gian thực đang gián đoạn
    const onReceive = notifications.addNotificationReceivedListener(
      () => void useNotificationStore.getState().refresh().catch(() => undefined),
    );
    return () => {
      onTap.remove();
      onReceive.remove();
    };
  }, []);

  // Đăng ký khi đăng nhập / đổi phiên; thử lại khi quay lại ứng dụng (VD vừa bật quyền trong Cài đặt)
  useEffect(() => {
    if (!token || !ready) return;
    void registerForPush();
    const subscription = AppState.addEventListener('change', (state) => state === 'active' && void registerForPush());
    return () => subscription.remove();
  }, [token, ready]);

  useEffect(() => {
    // Chưa đăng nhập (hoặc phiên vừa hết hạn): giữ lại, đăng nhập xong mới mở
    if (!tapped || !ready || userId == null || !useAuthStore.getState().isSessionValid()) return;
    setTapped(null);
    if (tapped.userId === userId) router.push(notificationTarget(tapped) ?? '/notifications');
  }, [tapped, ready, userId, token]);

  return null;
}
