import { Icon } from '@astryxdesign/core/Icon';
import { IconButton } from '@astryxdesign/core/IconButton';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Table, TableBody, TableCell, TableHeader, TableHeaderCell, TableRow } from '@astryxdesign/core/Table';
import { Text } from '@astryxdesign/core/Text';
import { Token } from '@astryxdesign/core/Token';
import { Tooltip } from '@astryxdesign/core/Tooltip';
import { ArrowLeftRight, Plus } from 'lucide-react';
import { Avatar } from '@/components/ui/Layout';
import { Badge } from '@/components/ui/Feedback';
import { formatDayMonth, weekdayLabels } from '@/lib/dates';
import type { EffectiveStaffing, EmployeeAvailability, Schedule, Shift, StaffPosition } from '@/types/scheduling';
import {
  countByPosition,
  countStaffed,
  isStaffed,
  positionFill,
  scheduleColor,
  scheduleStateLabel,
  staffingLabel,
  staffingState,
  type StaffingState,
} from '../scheduleUi';

export interface GridEmployee {
  id: number;
  fullName: string;
  employeeCode: string;
  avatarUrl?: string | null;
}

interface Props {
  days: string[];
  today: string;
  employees: GridEmployee[];
  schedules: Schedule[];
  /** Các ca của chi nhánh — ca có định biên được tổng hợp thành hàng riêng ở cuối lưới. */
  shifts: Shift[];
  /** Định biên hiệu lực (đã áp ngoại lệ theo ngày / thứ) của các ô có giới hạn trong tuần. */
  staffing: EffectiveStaffing[];
  /** Chức vụ của nhân sự chi nhánh — để đánh dấu ca đứng vị trí kiêm nhiệm. */
  staffPositions: Map<number, StaffPosition>;
  /** Lịch rảnh tuần đang xem theo người; null = đang tắt hiển thị. */
  availability: Map<number, EmployeeAvailability> | null;
  /** Bấm một ô định biên để đặt ngoại lệ cho ca và ngày đó. */
  onStaffing: (shift: Shift, day: string) => void;
  onAdd: (employee: GridEmployee, day: string) => void;
  onOpen: (schedule: Schedule) => void;
}

const stateTone: Record<StaffingState, 'amber' | 'green' | 'blue' | 'red'> = { short: 'amber', ok: 'blue', full: 'green', over: 'red' };

/** Lưới tuần: mỗi hàng một nhân viên, mỗi cột một ngày; ô chứa các ca đã xếp và nút thêm ca (ngày chưa qua). */
export function ScheduleGrid({ days, today, employees, schedules, shifts, staffing, staffPositions, availability, onStaffing, onAdd, onOpen }: Props) {
  const staffed = countStaffed(schedules);
  const byPosition = countByPosition(schedules);
  const shiftCode = new Map(shifts.map((s) => [s.id, s.shiftCode]));
  // Lịch rảnh chỉ có ý nghĩa khi tuần còn ngày để xếp
  const weekAvailability = days[6] >= today ? availability : null;
  // Cột rộng hơn khi hiện lịch rảnh để nhãn "Ngoài lịch rảnh" không bị cắt
  const dayWidth = weekAvailability ? 128 : 112;
  const limitOf = new Map(staffing.map((e) => [`${e.shiftId}|${e.date}`, e]));
  const limitedShiftIds = new Set(staffing.map((e) => e.shiftId));
  const limited = shifts.filter((s) => limitedShiftIds.has(s.id));
  const byCell = new Map<string, Schedule[]>();
  for (const s of schedules) {
    const key = `${s.userId}|${s.workDate}`;
    byCell.set(key, [...(byCell.get(key) ?? []), s]);
  }

  return (
    <div className="overflow-x-auto">
      <div style={{ minWidth: 300 + 7 * dayWidth }}>
        <Table dividers="grid" density="compact" verticalAlign="top">
          <TableHeader>
            <TableRow>
              <TableHeaderCell style={{ width: 300, minWidth: 300 }}>Nhân viên</TableHeaderCell>
              {days.map((day, i) => (
                <TableHeaderCell key={day} style={{ minWidth: dayWidth }}>
                  <HStack gap={1} vAlign="center" wrap="wrap">
                    <Text weight="semibold" color={day === today ? 'accent' : undefined}>
                      {weekdayLabels[i]}
                    </Text>
                    <Text type="supporting" hasTabularNumbers>
                      {formatDayMonth(day)}
                    </Text>
                    {day === today && <Badge tone="blue">Hôm nay</Badge>}
                  </HStack>
                </TableHeaderCell>
              ))}
            </TableRow>
          </TableHeader>
          <TableBody>
            {employees.map((emp) => {
              const primaryId = staffPositions.get(emp.id)?.primary?.id;
              const registered = weekAvailability?.get(emp.id);
              return (
              <TableRow key={emp.id}>
                <TableCell>
                  <HStack gap={2} vAlign="center">
                    <Avatar name={emp.fullName} url={emp.avatarUrl} size={24} />
                    <Text weight="medium" maxLines={1}>
                      {emp.fullName}
                    </Text>
                    <span className="shrink-0 whitespace-nowrap">
                      <Text type="supporting">{emp.employeeCode}</Text>
                    </span>
                    {registered && !registered.submitted && (
                      <span className="shrink-0 whitespace-nowrap">
                        <Badge tone="amber">Chưa đăng ký</Badge>
                      </span>
                    )}
                  </HStack>
                </TableCell>
                {days.map((day) => {
                  const items = byCell.get(`${emp.id}|${day}`) ?? [];
                  // Chỉ tô các ngày còn xếp được của người đã nộp lịch rảnh
                  const submitted = registered?.submitted && day >= today ? registered : undefined;
                  const free = submitted?.slots.filter((slot) => slot.date === day).map((slot) => slot.shiftId) ?? [];
                  const outside = submitted != null && items.some((s) => isStaffed(s) && !free.includes(s.shiftId));
                  const tint = !submitted ? '' : free.length > 0 ? 'bg-[var(--color-background-green)]' : 'bg-muted';
                  return (
                    <TableCell key={day}>
                      {/* Lề âm để nền tô không lấy mất chỗ của ô: token và nút thêm vẫn nằm một hàng */}
                      <div className={`-mx-1 rounded-md p-1 ${tint}`}>
                        <VStack gap={0.5} hAlign="start">
                          <HStack gap={1} vAlign="center" wrap="wrap">
                            {items.map((s) => {
                              const otherPosition = primaryId != null && s.positionId != null && s.positionId !== primaryId;
                              const position = s.positionTitle ? ` · Vị trí: ${s.positionTitle}${otherPosition ? ' (kiêm nhiệm)' : ''}` : '';
                              return (
                                <Tooltip
                                  key={s.id}
                                  content={`${s.shiftName} · ${s.startTime}–${s.endTime}${s.isCrossDay ? ' (qua đêm)' : ''} · ${scheduleStateLabel(s)}${position}`}
                                >
                                  <Token
                                    size="sm"
                                    color={scheduleColor(s)}
                                    icon={otherPosition ? <Icon icon={ArrowLeftRight} size="xsm" /> : undefined}
                                    label={s.status === 'cancelled' ? `${s.shiftCode} (hủy)` : s.shiftCode}
                                    onClick={() => onOpen(s)}
                                  />
                                </Tooltip>
                              );
                            })}
                            {day >= today && (
                              <IconButton
                                variant="ghost"
                                size="sm"
                                label={`Xếp ca cho ${emp.fullName} ngày ${formatDayMonth(day)}`}
                                tooltip="Xếp ca"
                                icon={<Icon icon={Plus} size="sm" />}
                                onClick={() => onAdd(emp, day)}
                              />
                            )}
                          </HStack>
                          {submitted && (
                            <Text type="supporting" maxLines={2}>
                              {free.length > 0 ? `Rảnh: ${free.map((id) => shiftCode.get(id) ?? `#${id}`).join(', ')}` : 'Bận'}
                            </Text>
                          )}
                          {outside && <Badge tone="amber">Ngoài lịch rảnh</Badge>}
                        </VStack>
                      </div>
                    </TableCell>
                  );
                })}
              </TableRow>
              );
            })}
            {limited.map((shift) => (
              <TableRow key={`staffing-${shift.id}`}>
                <TableCell>
                  <VStack gap={0}>
                    <Text weight="medium" maxLines={1}>
                      Định biên · {shift.shiftCode}
                    </Text>
                    <Text type="supporting">
                      Mặc định: {staffingLabel(shift)}
                      {staffing.some((e) => e.shiftId === shift.id && e.positions.length > 0) ? ' · có theo vị trí' : ''}
                    </Text>
                  </VStack>
                </TableCell>
                {days.map((day) => {
                  const count = staffed.get(`${shift.id}|${day}`) ?? 0;
                  const limits = limitOf.get(`${shift.id}|${day}`) ?? { minStaff: null, maxStaff: null, source: 'default' as const, note: null, positions: [] };
                  const state = staffingState(count, limits);
                  const exception = limits.source !== 'default';
                  const upcoming = day >= today;
                  const fill = positionFill(byPosition, shift.id, day, limits.positions);
                  const missing = upcoming ? fill.filter((p) => p.filled < p.headcount).length : 0;
                  // Ngày đã qua không cảnh báo thiếu người nữa (không xếp thêm được)
                  const tone = missing > 0 && state !== 'over' ? 'amber' : !upcoming && state === 'short' ? 'blue' : stateTone[state];
                  const byRole = fill.length > 0 ? ` · Theo vị trí: ${fill.map((p) => `${p.positionTitle} ${p.filled}/${p.headcount}`).join(', ')}` : '';
                  const detail =
                    state === 'short'
                      ? `Thiếu ${limits.minStaff! - count} người (cần tối thiểu ${limits.minStaff})`
                      : state === 'full'
                        ? 'Đã đủ người, không xếp thêm được'
                        : state === 'over'
                          ? `Vượt tối đa ${limits.maxStaff} người (định biên bị hạ sau khi đã xếp)`
                          : missing > 0
                            ? 'Chưa đủ người theo vị trí'
                            : 'Trong định biên';
                  const source = exception ? ` · Ngoại lệ ${limits.source === 'date' ? 'theo ngày' : 'theo thứ'}${limits.note ? `: ${limits.note}` : ''}` : '';
                  return (
                    <TableCell key={day}>
                      <Tooltip content={`${shift.name}: ${count} người · ${detail}${byRole}${source}. Bấm để đặt ngoại lệ.`}>
                        <button
                          type="button"
                          className="cursor-pointer text-left"
                          aria-label={`Định biên ${shift.shiftCode} ngày ${formatDayMonth(day)}: ${count} người`}
                          onClick={() => onStaffing(shift, day)}
                        >
                          <VStack gap={0.5} hAlign="start">
                            <Badge tone={tone}>{limits.maxStaff != null ? `${count}/${limits.maxStaff}` : `${count} người`}</Badge>
                            {missing > 0 && <Text type="supporting">Thiếu {missing} vị trí</Text>}
                            {exception && <Text type="supporting">Ngoại lệ</Text>}
                          </VStack>
                        </button>
                      </Tooltip>
                    </TableCell>
                  );
                })}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
    </div>
  );
}
