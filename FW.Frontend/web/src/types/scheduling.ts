import type { PagedQuery } from './api';

// ---------------------------------------------------------------- Face ID

/** Khớp FaceProfileStatusDto ở backend (không chứa vector đặc trưng). */
export interface FaceStatus {
  registered: boolean;
  sampleImageUrl: string | null;
  modelName: string | null;
  registeredAt: string | null;
  updatedAt: string | null;
}

// ---------------------------------------------------------------- Khung ca

/** Khớp ShiftDto ở backend. Giờ dạng "HH:mm". */
export interface Shift {
  id: number;
  shiftCode: string;
  name: string;
  /** null = ca dùng chung mọi chi nhánh. */
  branchId: number | null;
  startTime: string;
  endTime: string;
  breakMinutes: number;
  /** Số phút làm việc thực tế (đã trừ giờ nghỉ). */
  workingMinutes: number;
  workUnits: number;
  isNightShift: boolean;
  isCrossDay: boolean;
  lateGraceMinutes: number;
  earlyLeaveGraceMinutes: number;
  /** Số người tối thiểu mỗi ngày (mỗi chi nhánh); chưa đủ thì cảnh báo. null = không yêu cầu. */
  minStaff: number | null;
  /** Số người tối đa mỗi ngày (mỗi chi nhánh); đủ rồi thì không xếp thêm được. null = không giới hạn. */
  maxStaff: number | null;
  /** Người đang xem được sửa/xóa ca này không. */
  canEdit: boolean;
  createdAt: string;
  updatedAt: string | null;
}

export interface ShiftDetail {
  shift: Shift;
  /** Đã được xếp lịch → không đổi được giờ giấc, hệ số công, ca đêm, chi nhánh. */
  isInUse: boolean;
}

export interface ShiftFilter extends PagedQuery {
  branchId?: number | '';
  includeShared?: boolean;
}

export interface ShiftRequest {
  shiftCode: string;
  name: string;
  branchId: number | null;
  startTime: string;
  endTime: string;
  breakMinutes: number;
  workUnits: number;
  isNightShift: boolean;
  lateGraceMinutes: number;
  earlyLeaveGraceMinutes: number;
  minStaff: number | null;
  maxStaff: number | null;
}

// ---------------------------------------------------------------- Ngoại lệ định biên (Task 6.6, bước 2)

export type StaffingScope = 'date' | 'weekday';
/** Nguồn của định biên hiệu lực: mặc định của ca, ngoại lệ theo thứ, hoặc ngoại lệ đúng ngày. */
export type StaffingSource = 'default' | 'weekday' | 'date';

/** Khớp StaffingRuleDto ở backend. */
export interface StaffingRule {
  id: number;
  branchId: number;
  shiftId: number;
  shiftCode: string;
  shiftName: string;
  scope: StaffingScope;
  /** yyyy-MM-dd khi scope = 'date'. */
  date: string | null;
  /** 1 (Thứ Hai) … 7 (Chủ nhật) khi scope = 'weekday'. */
  dayOfWeek: number | null;
  minStaff: number | null;
  maxStaff: number | null;
  note: string | null;
  createdAt: string;
}

export interface StaffingRuleRequest {
  branchId?: number;
  shiftId: number;
  scope: StaffingScope;
  date?: string;
  dayOfWeek?: number;
  minStaff: number | null;
  maxStaff: number | null;
  note: string | null;
}

/** Số người cần cho một chức vụ. */
export interface PositionHeadcount {
  positionId: number;
  positionTitle: string;
  headcount: number;
}

/** Khớp EffectiveStaffingDto: định biên hiệu lực của một ca trong một ngày (chỉ các ô có giới hạn hoặc có yêu cầu theo vị trí). */
export interface EffectiveStaffing {
  shiftId: number;
  date: string;
  minStaff: number | null;
  maxStaff: number | null;
  source: StaffingSource;
  note: string | null;
  /** Yêu cầu theo vị trí của ô này; rỗng = không yêu cầu. minStaff đã tính cả tổng các vị trí. */
  positions: PositionHeadcount[];
}

// ---------------------------------------------------------------- Quy tắc chấm công

export type ViolationType = 'late' | 'early_leave';

export interface ViolationRule {
  id: number;
  violationType: ViolationType;
  minMinutes: number;
  deductWorkUnits: number;
  penaltyAmount: number;
  description: string | null;
}

export interface AttendancePolicy {
  standardWorkDays: number;
  rules: ViolationRule[];
}

export interface AttendancePolicyRequest {
  standardWorkDays: number;
  rules: Omit<ViolationRule, 'id'>[];
}

// ---------------------------------------------------------------- Lịch làm việc

export type ScheduleStatus = 'scheduled' | 'in_progress' | 'completed' | 'absent' | 'cancelled' | 'on_leave';

/** Khớp ScheduleDto ở backend. workDate dạng yyyy-MM-dd. */
export interface Schedule {
  id: number;
  userId: number;
  employeeCode: string;
  fullName: string;
  shiftId: number;
  shiftCode: string;
  shiftName: string;
  startTime: string;
  endTime: string;
  isCrossDay: boolean;
  branchId: number;
  workDate: string;
  status: ScheduleStatus;
  isPublished: boolean;
  publishedAt: string | null;
  /** Vị trí đứng trong ca (chức vụ chính nếu không ghi riêng); null = người này chưa có chức vụ. */
  positionId: number | null;
  positionTitle: string | null;
}

export interface ScheduleRange {
  branchId?: number;
  fromDate: string;
  toDate: string;
}

export interface ScheduleItem {
  userId: number;
  shiftId: number;
  workDate: string;
  /** Chỉ ghi khi đứng vị trí kiêm nhiệm; bỏ trống = theo chức vụ chính. */
  positionId?: number;
}

export interface ScheduleBatchResult {
  created: number;
  skipped: number;
  skippedReasons: string[];
}

// ---------------------------------------------------------------- Tự phân ca

/** Một ca được đề xuất. positionId = vị trí cần ghi lên ca khi lưu (null = theo chức vụ chính). */
export interface AutoAssignment {
  userId: number;
  shiftId: number;
  workDate: string;
  positionId: number | null;
  employeeCode: string;
  fullName: string;
  employmentType: string;
  /** Vị trí trong định biên được lấp; null = chỗ "ai làm cũng được". */
  fillsPositionId: number | null;
  fillsPositionTitle: string | null;
  isSecondary: boolean;
  registered: boolean;
}

export interface AutoShortage {
  positionId: number | null;
  positionTitle: string | null;
  missing: number;
  reasons: string[];
}

export interface AutoSlot {
  workDate: string;
  shiftId: number;
  shiftCode: string;
  shiftName: string;
  startTime: string;
  endTime: string;
  required: number;
  existing: number;
  proposed: number;
  shortages: AutoShortage[];
}

export interface AutoEmployee {
  userId: number;
  employeeCode: string;
  fullName: string;
  employmentType: string;
  registered: boolean;
  existingShifts: number;
  proposedShifts: number;
  /** Tổng giờ trong tuần nếu lưu toàn bộ đề xuất. */
  totalHours: number;
}

/** Khớp AutoSchedulePreviewDto: đề xuất phân ca của một tuần, chưa lưu gì. */
export interface AutoSchedulePreview {
  branchId: number;
  weekStart: string;
  weekEnd: string;
  deadline: string;
  isClosed: boolean;
  requiredCount: number;
  proposedCount: number;
  missingCount: number;
  assignments: AutoAssignment[];
  slots: AutoSlot[];
  employees: AutoEmployee[];
  warnings: string[];
}

/** Khớp SchedulingSettingsDto — áp dụng toàn công ty. */
export interface SchedulingSettings {
  /** 1 (Thứ Hai) … 7 (Chủ nhật) của tuần liền trước tuần được đăng ký. */
  availabilityDeadlineDay: number;
  /** HH:mm */
  availabilityDeadlineTime: string;
  maxShiftsPerDay: number;
  partTimeMaxWeeklyHours: number;
  minRestHours: number;
}

// ---------------------------------------------------------------- Định biên theo vị trí

export type PositionScope = 'default' | StaffingScope;

/** Khớp PositionRequirementDto: số người theo chức vụ của một ca trong một phạm vi. */
export interface PositionRequirement {
  branchId: number;
  shiftId: number;
  shiftCode: string;
  shiftName: string;
  scope: PositionScope;
  date: string | null;
  dayOfWeek: number | null;
  total: number;
  positions: PositionHeadcount[];
}

export interface PositionRequirementKey {
  branchId?: number;
  shiftId: number;
  scope: PositionScope;
  date?: string;
  dayOfWeek?: number;
}

export interface PositionRequirementRequest extends PositionRequirementKey {
  positions: { positionId: number; headcount: number }[];
}

// ---------------------------------------------------------------- Chức vụ kiêm nhiệm

export interface PositionRef {
  id: number;
  title: string;
}

/** Khớp StaffPositionDto: chức vụ chính và kiêm nhiệm của một nhân viên. */
export interface StaffPosition {
  userId: number;
  employeeCode: string;
  fullName: string;
  employmentType: string;
  primary: PositionRef | null;
  secondary: PositionRef[];
}

// ---------------------------------------------------------------- Lịch rảnh

export interface AvailabilitySlot {
  date: string;
  shiftId: number;
}

export interface EmployeeAvailability {
  userId: number;
  employeeCode: string;
  fullName: string;
  employmentType: string;
  /** Đã nộp chưa — nộp mà slots rỗng nghĩa là bận cả tuần. */
  submitted: boolean;
  submittedAt: string | null;
  slots: AvailabilitySlot[];
}

/** Khớp BranchAvailabilityDto. */
export interface BranchAvailability {
  branchId: number;
  weekStart: string;
  weekEnd: string;
  deadline: string;
  isClosed: boolean;
  submittedCount: number;
  employees: EmployeeAvailability[];
}
