import { isRunningInExpoGo } from 'expo';
import Constants from 'expo-constants';
import { Platform } from 'react-native';
import { notificationApi } from './notificationApi';
import { useAuthStore } from '@/stores/authStore';
import type { NotificationType } from '@/types/notification';

/**
 * Thông báo đẩy khi ứng dụng đóng hoặc chạy nền (Expo Push → FCM). Chỉ chạy trên bản cài Android (APK):
 * Expo Go không nhận được thông báo đẩy, bản web chỉ để xem thử giao diện. Khi ứng dụng đang mở, tin báo đã hiện bằng
 * banner trong ứng dụng (SignalR) nên thông báo đẩy không hiện thêm.
 */
type Notifications = typeof import('expo-notifications');

/** Trùng tên kênh máy chủ gửi tới. */
const CHANNEL_ID = 'default';
const REMOVE_TIMEOUT_MS = 5_000;

let library: Notifications | null = null;

/** Nạp muộn: chỉ nạp thư viện ở nơi dùng được (nạp trong Expo Go trên Android sẽ báo lỗi). */
export function pushLibrary(): Notifications | null {
  if (Platform.OS !== 'android' || isRunningInExpoGo()) return null;
  if (!library) {
    library = require('expo-notifications') as Notifications;
    library.setNotificationHandler({
      handleNotification: async () => ({ shouldShowBanner: false, shouldShowList: false, shouldPlaySound: false, shouldSetBadge: false }),
    });
  }
  return library;
}

/** Mã của máy này đã gửi lên máy chủ, và phiên đã dùng để gửi. */
let registered: { deviceToken: string; accessToken: string } | null = null;
let registering: Promise<void> = Promise.resolve();
/** Chỉ hỏi quyền một lần mỗi lần mở app: đóng hộp thoại làm app “quay lại”, hỏi tiếp sẽ thành hỏi dồn. */
let askedPermission = false;

async function register(notifications: Notifications): Promise<void> {
  const { accessToken } = useAuthStore.getState();
  if (!accessToken || registered?.accessToken === accessToken) return;

  // Android 13 trở lên chỉ hỏi quyền được sau khi ứng dụng đã có kênh thông báo
  await notifications.setNotificationChannelAsync(CHANNEL_ID, {
    name: 'Thông báo công việc',
    importance: notifications.AndroidImportance.HIGH,
  });
  let permission = await notifications.getPermissionsAsync();
  if (!permission.granted && permission.canAskAgain && !askedPermission) {
    askedPermission = true;
    permission = await notifications.requestPermissionsAsync();
  }
  if (!permission.granted) return;

  const projectId = Constants.expoConfig?.extra?.eas?.projectId as string | undefined;
  const { data } = await notifications.getExpoPushTokenAsync({ projectId });
  // Trong lúc chờ người dùng đã đăng xuất hoặc đổi tài khoản: lượt đăng ký sau sẽ lo
  if (useAuthStore.getState().accessToken !== accessToken) return;
  await notificationApi.registerPushToken(data);
  registered = { deviceToken: data, accessToken };
}

/**
 * Đăng ký máy này nhận thông báo cho phiên đang đăng nhập. Gọi lại thoải mái: đã đăng ký cho phiên này thì bỏ qua.
 * Không thành công (mất mạng, chưa cấp quyền) thì lần mở lại ứng dụng sau thử tiếp.
 */
export function registerForPush(): Promise<void> {
  const notifications = pushLibrary();
  if (!notifications) return Promise.resolve();
  registering = registering
    .then(() => register(notifications))
    .catch((error) => console.warn('Chưa đăng ký được thông báo đẩy:', error instanceof Error ? error.message : error));
  return registering;
}

const withTimeout = <T>(promise: Promise<T>, ms: number): Promise<T> =>
  Promise.race([promise, new Promise<never>((_, reject) => setTimeout(() => reject(new Error('timeout')), ms))]);

/** Ngừng nhận thông báo trên máy này; gọi khi còn phiên đăng nhập, ngay trước khi đăng xuất. */
export async function disablePush(): Promise<void> {
  const notifications = pushLibrary();
  if (!notifications) return;
  const current = registered;
  registered = null;
  try {
    // Dọn các thông báo còn trên thanh trạng thái để người dùng máy sau không đọc được
    await notifications.dismissAllNotificationsAsync();
    const deviceToken = current?.deviceToken ?? (await withTimeout(currentDeviceToken(notifications), REMOVE_TIMEOUT_MS));
    if (deviceToken) await withTimeout(notificationApi.removePushToken(deviceToken), REMOVE_TIMEOUT_MS);
  } catch {
    // Không báo được máy chủ (mất mạng): thu hồi mã ngay trên máy để thông báo của tài khoản này không còn tới
    await withTimeout(notifications.unregisterForNotificationsAsync(), REMOVE_TIMEOUT_MS).catch(() => undefined);
  }
}

/** Mã của máy khi lần mở ứng dụng này chưa đăng ký được; null nếu chưa từng được cấp quyền (không có gì để hủy). */
async function currentDeviceToken(notifications: Notifications): Promise<string | null> {
  await registering;
  if (!(await notifications.getPermissionsAsync()).granted) return null;
  const projectId = Constants.expoConfig?.extra?.eas?.projectId as string | undefined;
  return (await notifications.getExpoPushTokenAsync({ projectId })).data;
}

/** Thông tin đi kèm một thông báo đẩy (xem PushDeliveryService ở backend). */
export interface PushData {
  type: NotificationType;
  referenceId: string | null;
  /** Người nhận — chạm vào thông báo khi đang đăng nhập tài khoản khác thì không mở. */
  userId: number;
}

export function readPushData(data: unknown): PushData | null {
  const { type, referenceId, userId } = (data ?? {}) as Record<string, unknown>;
  if (typeof type !== 'string' || typeof userId !== 'number') return null;
  return { type: type as NotificationType, referenceId: typeof referenceId === 'string' ? referenceId : null, userId };
}
