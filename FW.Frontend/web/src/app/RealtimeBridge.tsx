import { useEffect } from 'react';
import { createHubConnection, keepConnected } from '@/services/signalrClient';
import { emitChat, useChatStore } from '@/stores/chatStore';
import { useNotificationStore } from '@/stores/notificationStore';
import { useAuthStore } from '@/stores/authStore';
import { toast } from '@/stores/toastStore';
import type { ChatMessage, ConversationReadEvent, MessageDeletedEvent } from '@/types/chat';

const quietly = (promise: Promise<unknown>) => void promise.catch(() => undefined);

/**
 * Giữ hai kết nối SignalR của người dùng đang đăng nhập: thông báo (/hubs/notifications) và chat (/hubs/chat).
 * Cập nhật huy hiệu chưa đọc, danh sách phòng chat và báo bằng toast; tự nạp lại số liệu khi kết nối lại.
 * Không hiển thị gì — đặt một lần trong khung Admin.
 */
export function RealtimeBridge() {
  const token = useAuthStore((s) => s.accessToken);
  const userId = useAuthStore((s) => s.user?.id);

  useEffect(() => {
    if (!token || userId == null) return;
    const notifications = createHubConnection('notifications');
    const chat = createHubConnection('chat');

    const refreshNotifications = () => quietly(useNotificationStore.getState().refresh());
    const refreshChat = () => quietly(useChatStore.getState().load());

    // Tin báo SignalR không kèm mã thông báo và trạng thái đọc → nạp lại từ máy chủ để có bản ghi đầy đủ
    notifications.on('ReceiveNotification', (n: { title: string }) => {
      toast.info(n.title);
      refreshNotifications();
    });

    chat.on('ReceiveMessage', (message: ChatMessage) => {
      const store = useChatStore.getState();
      store.applyMessage(message, userId);
      emitChat({ kind: 'message', message });
      if (message.senderId !== userId && store.activeId !== message.conversationId) {
        toast.info(`${message.senderName}: ${message.imageUrl ? '[Hình ảnh]' : (message.content ?? '')}`);
      }
    });
    chat.on('MessageDeleted', (event: MessageDeletedEvent) => {
      emitChat({ kind: 'deleted', event });
      refreshChat(); // xem trước tin cuối có thể đã đổi
    });
    // Nhóm thay đổi (tạo mới, đổi tên, thêm / xóa thành viên, có người rời): nạp lại danh sách phòng
    chat.on('ConversationUpdated', refreshChat);
    chat.on('ConversationRead', (event: ConversationReadEvent) => useChatStore.getState().setUnread(event.conversationId, event.unreadCount));

    refreshNotifications();
    refreshChat();
    const stopNotifications = keepConnected(notifications, refreshNotifications);
    const stopChat = keepConnected(chat, refreshChat);

    return () => {
      stopNotifications();
      stopChat();
      useNotificationStore.getState().reset();
      useChatStore.getState().reset();
    };
  }, [token, userId]);

  return null;
}
