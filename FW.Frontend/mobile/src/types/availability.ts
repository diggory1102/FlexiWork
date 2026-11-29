/** Một ô (ngày yyyy-MM-dd, ca) làm được. */
export interface AvailabilitySlot {
  date: string;
  shiftId: number;
}

export interface AvailabilityShift {
  id: number;
  shiftCode: string;
  name: string;
  startTime: string;
  endTime: string;
  isCrossDay: boolean;
}

/** Khớp MyAvailabilityDto ở backend. */
export interface MyAvailability {
  weekStart: string;
  weekEnd: string;
  /** Giờ Việt Nam, dạng "yyyy-MM-ddTHH:mm:ss". */
  deadline: string;
  canEdit: boolean;
  lockedReason: string | null;
  /** Đã gửi chưa — gửi mà slots rỗng nghĩa là bận cả tuần. */
  submitted: boolean;
  submittedAt: string | null;
  shifts: AvailabilityShift[];
  slots: AvailabilitySlot[];
}
