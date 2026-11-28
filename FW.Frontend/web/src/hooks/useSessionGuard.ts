import { useEffect } from 'react';
import { syncSession } from '@/services/session';

/**
 * Kiểm tra phiên khi mở trang và mỗi lần quay lại tab: nhận thay đổi từ HR (khóa tài khoản, đổi vai trò…)
 * mà không phải chờ tới thao tác gọi API tiếp theo.
 */
export function useSessionGuard() {
  useEffect(() => {
    const check = () => {
      if (document.visibilityState === 'visible') void syncSession();
    };
    check();
    window.addEventListener('focus', check);
    document.addEventListener('visibilitychange', check);
    return () => {
      window.removeEventListener('focus', check);
      document.removeEventListener('visibilitychange', check);
    };
  }, []);
}
