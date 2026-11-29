import { api } from './apiClient';
import type { AvailabilitySlot, MyAvailability } from '@/types/availability';

export const availabilityApi = {
  /** Lịch rảnh của tôi; bỏ trống tuần = tuần sớm nhất còn đăng ký được. weekStart là Thứ Hai. */
  mine: (weekStart?: string) => api.get<MyAvailability>('/availability/me', { weekStart }),
  /** Gửi / sửa lịch rảnh của một tuần còn hạn (thay toàn bộ ca đã chọn). */
  save: (weekStart: string, slots: AvailabilitySlot[]) => api.put<MyAvailability>('/availability/me', { weekStart, slots }),
};
