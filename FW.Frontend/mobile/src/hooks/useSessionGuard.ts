import { useEffect } from 'react';
import { AppState } from 'react-native';
import { syncSession } from '@/services/session';

/**
 * Giữ phiên đăng nhập luôn đúng khi mở app / quay lại app: token hết hạn → đăng xuất; còn hạn → đồng bộ lại thông tin
 * người dùng để nhận thay đổi từ HR (bị khóa → đăng xuất; được cấp lại mật khẩu → bắt buộc đổi mật khẩu).
 */
export function useSessionGuard(hydrated: boolean) {
  useEffect(() => {
    if (!hydrated) return;

    void syncSession();
    const subscription = AppState.addEventListener('change', (state) => state === 'active' && void syncSession());
    return () => subscription.remove();
  }, [hydrated]);
}
