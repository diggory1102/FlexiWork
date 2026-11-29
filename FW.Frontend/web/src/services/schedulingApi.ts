import { api, cleanParams } from './apiClient';
import type { PaginatedResult } from '@/types/api';
import type {
  AttendancePolicy,
  AttendancePolicyRequest,
  AutoSchedulePreview,
  BranchAvailability,
  EffectiveStaffing,
  PositionRequirement,
  PositionRequirementKey,
  PositionRequirementRequest,
  Schedule,
  ScheduleBatchResult,
  ScheduleItem,
  ScheduleRange,
  Shift,
  ShiftDetail,
  ShiftFilter,
  ShiftRequest,
  StaffPosition,
  StaffingRule,
  StaffingRuleRequest,
  SchedulingSettings,
} from '@/types/scheduling';

export const shiftApi = {
  list: (filter: ShiftFilter) => api.get<PaginatedResult<Shift>>('/shifts', filter),
  get: (id: number) => api.get<ShiftDetail>(`/shifts/${id}`),
  /** Ca chi nhánh được phép xếp: ca dùng chung + ca riêng của chi nhánh. */
  available: (branchId: number) => api.get<Shift[]>(`/shifts/available/${branchId}`),
  create: (body: ShiftRequest) => api.post<Shift>('/shifts', body),
  update: (id: number, body: ShiftRequest) => api.put<Shift>(`/shifts/${id}`, body),
  remove: (id: number) => api.delete<null>(`/shifts/${id}`),
};

export const attendancePolicyApi = {
  get: () => api.get<AttendancePolicy>('/attendance-policy'),
  update: (body: AttendancePolicyRequest) => api.put<AttendancePolicy>('/attendance-policy', body),
};

export const scheduleApi = {
  /** Lưới lịch chi nhánh (gồm lịch nháp và ca đã hủy). */
  branch: (range: ScheduleRange) => api.get<Schedule[]>('/schedules', range),
  mine: (fromDate?: string, toDate?: string) => api.get<Schedule[]>('/schedules/me', { fromDate, toDate }),
  /** Xếp nhiều ca (bản nháp). Có xung đột → lỗi kèm danh sách lý do, không lưu ca nào. */
  create: (branchId: number | undefined, items: ScheduleItem[]) => api.post<ScheduleBatchResult>('/schedules', { branchId, items }),
  copy: (body: { branchId?: number; sourceFrom: string; targetFrom: string; days: number }) =>
    api.post<ScheduleBatchResult>('/schedules/copy', body),
  /** Đề xuất phân ca cho tuần (chỉ đọc); lưu các dòng được chọn bằng create. */
  autoPreview: (branchId: number | undefined, weekStart: string) =>
    api.post<AutoSchedulePreview>('/schedules/auto/preview', { branchId, weekStart }),
  publish: (range: ScheduleRange) => api.post<number>('/schedules/publish', range),
  deleteDrafts: (range: ScheduleRange) =>
    api.delete<number>(`/schedules/drafts?${new URLSearchParams(cleanParams(range) as Record<string, string>)}`),
  /** Đổi vị trí đứng của ca chưa chấm công; null = quay về theo chức vụ chính. */
  setPosition: (id: number, positionId: number | null) => api.put<null>(`/schedules/${id}/position`, { positionId }),
  /** Nháp → xóa hẳn; đã công bố & chưa tới giờ → hủy ca. */
  remove: (id: number) => api.delete<null>(`/schedules/${id}`),
};

/** Lịch rảnh nhân viên đã đăng ký cho một tuần (kèm người chưa đăng ký). */
export const availabilityApi = {
  branch: (branchId: number, weekStart: string) => api.get<BranchAvailability>('/availability', { branchId, weekStart }),
};

/** Hạn đăng ký lịch rảnh và giới hạn khi tự phân ca. Admin / HR sửa, Quản lý chỉ xem. */
export const schedulingSettingsApi = {
  get: () => api.get<SchedulingSettings>('/scheduling-settings'),
  update: (body: SchedulingSettings) => api.put<SchedulingSettings>('/scheduling-settings', body),
};

/** Số người cần cho từng chức vụ của ca (mặc định / theo thứ / theo ngày). */
export const positionRequirementApi = {
  list: (branchId?: number) => api.get<PositionRequirement[]>('/position-requirements', { branchId }),
  save: (body: PositionRequirementRequest) => api.put<PositionRequirement>('/position-requirements', body),
  remove: (key: PositionRequirementKey) =>
    api.delete<null>(`/position-requirements?${new URLSearchParams(cleanParams(key) as Record<string, string>)}`),
};

/** Chức vụ kiêm nhiệm của nhân sự chi nhánh. */
export const staffPositionApi = {
  list: (branchId?: number) => api.get<StaffPosition[]>('/staff-positions', { branchId }),
  setSecondary: (userId: number, positionIds: number[]) => api.put<StaffPosition>(`/staff-positions/${userId}`, { positionIds }),
};

/** Ngoại lệ định biên ca theo chi nhánh / ngày / thứ trong tuần. */
export const staffingApi = {
  /** Mọi ngoại lệ theo thứ và các ngoại lệ theo ngày từ hôm nay của chi nhánh. */
  rules: (branchId?: number) => api.get<StaffingRule[]>('/staffing-rules', { branchId }),
  /** Định biên hiệu lực (đã áp ngoại lệ) của các ca trong khoảng ngày — chỉ các ô có giới hạn. */
  effective: (range: ScheduleRange) => api.get<EffectiveStaffing[]>('/staffing-rules/effective', range),
  save: (body: StaffingRuleRequest) => api.put<StaffingRule>('/staffing-rules', body),
  remove: (id: number) => api.delete<null>(`/staffing-rules/${id}`),
};
