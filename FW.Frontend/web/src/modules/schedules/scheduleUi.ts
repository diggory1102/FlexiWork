import type { PositionHeadcount, Schedule, ScheduleStatus, Shift } from '@/types/scheduling';

type TokenColor = 'default' | 'red' | 'orange' | 'yellow' | 'green' | 'teal' | 'cyan' | 'blue' | 'purple' | 'pink' | 'gray';

export const scheduleStatusLabels: Record<ScheduleStatus, string> = {
  scheduled: 'Chưa vào ca',
  in_progress: 'Đang làm',
  completed: 'Đã hoàn thành',
  absent: 'Vắng mặt',
  cancelled: 'Đã hủy',
  on_leave: 'Nghỉ phép',
};

/** Màu thẻ ca trên lưới: nháp (cam) → đã công bố (xanh dương) → kết quả chấm công. */
export function scheduleColor(s: Schedule): TokenColor {
  if (s.status === 'cancelled') return 'gray';
  if (!s.isPublished) return 'orange';
  switch (s.status) {
    case 'in_progress':
      return 'teal';
    case 'completed':
      return 'green';
    case 'absent':
      return 'red';
    case 'on_leave':
      return 'purple';
    default:
      return 'blue';
  }
}

export function scheduleStateLabel(s: Schedule): string {
  if (s.status === 'cancelled') return 'Đã hủy';
  return s.isPublished ? `Đã công bố · ${scheduleStatusLabels[s.status]}` : 'Bản nháp (nhân viên chưa thấy)';
}

export const legend: { color: TokenColor; label: string }[] = [
  { color: 'orange', label: 'Bản nháp' },
  { color: 'blue', label: 'Đã công bố' },
  { color: 'green', label: 'Đã hoàn thành' },
  { color: 'red', label: 'Vắng mặt' },
  { color: 'purple', label: 'Nghỉ phép' },
  { color: 'gray', label: 'Đã hủy' },
];

export const shiftLabel = (s: Pick<Shift, 'shiftCode' | 'startTime' | 'endTime'>) => `${s.shiftCode} · ${s.startTime}–${s.endTime}`;

// ---------------------------------------------------------------- Định biên ca

/** "2–4 người", "Tối đa 3", "Tối thiểu 2" hoặc "Không giới hạn". */
export function staffingLabel(s: Pick<Shift, 'minStaff' | 'maxStaff'>): string {
  const { minStaff: min, maxStaff: max } = s;
  if (min != null && max != null) return min === max ? `${max} người` : `${min}–${max} người`;
  if (max != null) return `Tối đa ${max}`;
  if (min != null) return `Tối thiểu ${min}`;
  return 'Không giới hạn';
}

/** Ca có khai báo định biên (tối thiểu hoặc tối đa) không. */
export const hasStaffing = (s: Pick<Shift, 'minStaff' | 'maxStaff'>) => s.minStaff != null || s.maxStaff != null;

/** Ca còn giữ chỗ (bỏ ca đã hủy và ca nghỉ phép — giống cách backend đếm). */
export const isStaffed = (s: Schedule) => s.status !== 'cancelled' && s.status !== 'on_leave';

/** Số người đang giữ chỗ của ca trong từng ngày: khóa `${shiftId}|${ngày}`. */
export function countStaffed(schedules: Schedule[]): Map<string, number> {
  const counts = new Map<string, number>();
  for (const s of schedules) {
    if (!isStaffed(s)) continue;
    const key = `${s.shiftId}|${s.workDate}`;
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return counts;
}

/** Số người đang đứng từng vị trí: khóa `${shiftId}|${ngày}|${positionId}`. */
export function countByPosition(schedules: Schedule[]): Map<string, number> {
  const counts = new Map<string, number>();
  for (const s of schedules) {
    if (!isStaffed(s) || s.positionId == null) continue;
    const key = `${s.shiftId}|${s.workDate}|${s.positionId}`;
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return counts;
}

export interface PositionFill extends PositionHeadcount {
  filled: number;
}

/** Yêu cầu theo vị trí của một ô, kèm số người đang đứng mỗi vị trí. */
export function positionFill(counts: Map<string, number>, shiftId: number, day: string, positions: PositionHeadcount[]): PositionFill[] {
  return positions.map((p) => ({ ...p, filled: counts.get(`${shiftId}|${day}|${p.positionId}`) ?? 0 }));
}

/** Một ô (ngày, ca) chưa đủ người. */
export interface Shortage {
  day: string;
  shiftCode: string;
  missing: number;
  /** "Pha chế 1, Thu ngân 1"; rỗng = chỉ thiếu số người chung. */
  positions: string;
}

/**
 * Các ô còn thiếu người từ hôm nay: thiếu theo vị trí hoặc dưới số tối thiểu (cùng cách đếm với hàng định biên trên lưới).
 * Số thiếu lấy số lớn hơn giữa hai cách, vì một người thêm vào có thể bù cả hai.
 */
export function weekShortages(
  today: string,
  shifts: Shift[],
  staffing: { shiftId: number; date: string; minStaff: number | null; positions: PositionHeadcount[] }[],
  schedules: Schedule[],
): Shortage[] {
  const staffed = countStaffed(schedules);
  const byPosition = countByPosition(schedules);
  const code = new Map(shifts.map((s) => [s.id, s.shiftCode]));
  return staffing
    .filter((cell) => cell.date >= today)
    .flatMap((cell) => {
      const short = positionFill(byPosition, cell.shiftId, cell.date, cell.positions).filter((p) => p.filled < p.headcount);
      const byRole = short.reduce((sum, p) => sum + p.headcount - p.filled, 0);
      const total = (cell.minStaff ?? 0) - (staffed.get(`${cell.shiftId}|${cell.date}`) ?? 0);
      const missing = Math.max(byRole, total, 0);
      if (missing === 0) return [];
      const positions = short.map((p) => `${p.positionTitle} ${p.headcount - p.filled}`).join(', ');
      return [{ day: cell.date, shiftCode: code.get(cell.shiftId) ?? `#${cell.shiftId}`, missing, positions }];
    })
    .sort((a, b) => a.day.localeCompare(b.day) || a.shiftCode.localeCompare(b.shiftCode));
}

export type StaffingState = 'short' | 'ok' | 'full' | 'over';

/** short: chưa đủ tối thiểu · ok: trong khoảng · full: chạm tối đa · over: vượt tối đa (sau khi hạ định biên). */
export function staffingState(count: number, s: { minStaff: number | null; maxStaff: number | null }): StaffingState {
  if (s.maxStaff != null && count > s.maxStaff) return 'over';
  if (s.maxStaff != null && count === s.maxStaff) return 'full';
  if (s.minStaff != null && count < s.minStaff) return 'short';
  return 'ok';
}
