import { api } from './apiClient';
import type { PaginatedResult } from '@/types/api';
import type { AppNotification } from '@/types/notification';

export const notificationApi = {
  list: (params: { pageIndex?: number; pageSize?: number; unreadOnly?: boolean } = {}) => api.get<PaginatedResult<AppNotification>>('/notifications', params),
  unreadCount: () => api.get<{ count: number }>('/notifications/unread-count'),
  markRead: (id: number) => api.post<void>(`/notifications/${id}/read`),
  markAllRead: () => api.post<void>('/notifications/read-all'),
  /** Mã Expo Push của máy này: đăng ký sau khi đăng nhập, hủy khi đăng xuất. */
  registerPushToken: (token: string) => api.put<void>('/notifications/push-token', { token }),
  removePushToken: (token: string) => api.post<void>('/notifications/push-token/remove', { token }),
};
