import { useCallback, useEffect, useRef, useState } from 'react';
import { Banner } from '@astryxdesign/core/Banner';
import { CheckboxInput } from '@astryxdesign/core/CheckboxInput';
import { Collapsible } from '@astryxdesign/core/Collapsible';
import { Divider } from '@astryxdesign/core/Divider';
import { Selector } from '@astryxdesign/core/Selector';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Text } from '@astryxdesign/core/Text';
import { Badge, EmptyState, ErrorList, Spinner, type ErrorDetail } from '@/components/ui/Feedback';
import { scheduleApi } from '@/services/schedulingApi';
import { getErrorDetail } from '@/services/apiClient';
import { toast } from '@/stores/toastStore';
import { formatDayMonth, weekdayIndex, weekdayLabels } from '@/lib/dates';
import type { AutoAssignment, AutoSchedulePreview, AutoSlot, EmployeeAvailability, Schedule, Shift, StaffPosition } from '@/types/scheduling';
import { isStaffed } from '../scheduleUi';

/** Một dòng đề xuất đang được Quản lý xem xét: giữ hay bỏ, và giao cho ai. */
interface Row extends AutoAssignment {
  key: string;
  selected: boolean;
  proposedUserId: number;
}

interface Options {
  /** Đang mở chế độ tự phân ca: bật thì tạo đề xuất, tắt thì bỏ. */
  active: boolean;
  branchId: number | undefined;
  weekStart: string;
  shifts: Shift[];
  staff: Map<number, StaffPosition>;
  availability: Map<number, EmployeeAvailability> | null;
  /** Lịch đã có của tuần đang xem. */
  schedules: Schedule[];
  onSaved: () => void;
  onClose: () => void;
}

const slotKey = (x: { workDate: string; shiftId: number }) => `${x.workDate}|${x.shiftId}`;
const dayLabel = (day: string) => `${weekdayLabels[weekdayIndex(day)]}, ${formatDayMonth(day)}`;
const holds = (p: StaffPosition, positionId: number) => p.primary?.id === positionId || p.secondary.some((s) => s.id === positionId);
const countBy = <T,>(items: T[], key: (item: T) => string) => {
  const counts = new Map<string, number>();
  for (const item of items) counts.set(key(item), (counts.get(key(item)) ?? 0) + 1);
  return counts;
};

/**
 * Tự phân ca của một tuần: lấy đề xuất từ máy chủ (chưa lưu gì), cho bỏ chọn / đổi người rồi lưu các dòng được chọn thành lịch nháp.
 * Trả về phần thân hộp thoại cùng trạng thái cho các nút ở chân hộp thoại.
 */
export function useAutoSchedule({ active, branchId, weekStart, shifts, staff, availability, schedules, onSaved, onClose }: Options) {
  const [preview, setPreview] = useState<AutoSchedulePreview | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);
  // Chỉ nhận kết quả của lần gọi mới nhất (đóng hộp thoại hoặc tạo lại trong lúc đang tải)
  const latest = useRef(0);
  // Bấm lưu khi đang cuộn ở cuối danh sách: cuộn tới thông báo lỗi nằm đầu hộp thoại
  const errorBox = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (error) errorBox.current?.scrollIntoView({ block: 'nearest' });
  }, [error]);

  const reload = useCallback(async () => {
    const request = ++latest.current;
    setPreview(null);
    setRows([]);
    setError(null);
    setLoading(true);
    try {
      const { data } = await scheduleApi.autoPreview(branchId, weekStart);
      if (request !== latest.current) return;
      setPreview(data);
      setRows(data.assignments.map((a) => ({ ...a, key: `${slotKey(a)}|${a.userId}`, selected: true, proposedUserId: a.userId })));
    } catch (err) {
      if (request === latest.current) setError(getErrorDetail(err));
    } finally {
      if (request === latest.current) setLoading(false);
    }
  }, [branchId, weekStart]);

  useEffect(() => {
    if (active) void reload();
    return () => void latest.current++;
  }, [active, reload]);

  const chosen = rows.filter((r) => r.selected);
  const perSlot = countBy(chosen, (r) => `${slotKey(r)}|${r.userId}`);
  const hasDuplicate = [...perSlot.values()].some((n) => n > 1);
  const changed = chosen.some((r) => r.userId !== r.proposedUserId);

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      const { message } = await scheduleApi.create(
        branchId,
        chosen.map((r) => ({ userId: r.userId, shiftId: r.shiftId, workDate: r.workDate, positionId: r.positionId ?? undefined })),
      );
      toast.success(message);
      onSaved();
      onClose();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setSaving(false);
    }
  };

  const update = (key: string, patch: Partial<Row>) => setRows((list) => list.map((r) => (r.key === key ? { ...r, ...patch } : r)));

  /** Đổi người: vị trí ghi lên ca tính lại theo chức vụ chính của người mới. */
  const assign = (row: Row, userId: number) => {
    const person = staff.get(userId);
    if (!person) return;
    const secondary = row.fillsPositionId != null && person.primary?.id !== row.fillsPositionId;
    update(row.key, {
      userId,
      fullName: person.fullName,
      employeeCode: person.employeeCode,
      employmentType: person.employmentType,
      positionId: secondary ? row.fillsPositionId : null,
      isSecondary: secondary,
      registered: availability?.get(userId)?.submitted ?? false,
    });
  };

  const view = (() => {
    if (loading) {
      return (
        <HStack hAlign="center" padding={8}>
          <Spinner label="Đang tạo đề xuất" />
        </HStack>
      );
    }
    if (!preview) return <ErrorList error={error} />;

    const eligible = new Set(preview.employees.map((e) => e.userId));
    const existing = schedules.filter(isStaffed);
    const existingInSlot = new Set(existing.map((s) => `${slotKey(s)}|${s.userId}`));
    const existingPerDay = countBy(existing, (s) => `${s.userId}|${s.workDate}`);
    const chosenPerDay = countBy(chosen, (r) => `${r.userId}|${r.workDate}`);

    const isFree = (userId: number, row: Row) => {
      const a = availability?.get(userId);
      return !a?.submitted ? null : a.slots.some((s) => s.date === row.workDate && s.shiftId === row.shiftId);
    };
    const shiftsThatDay = (userId: number, row: Row) =>
      (existingPerDay.get(`${userId}|${row.workDate}`) ?? 0) +
      (chosenPerDay.get(`${userId}|${row.workDate}`) ?? 0) -
      (row.selected && row.userId === userId ? 1 : 0);

    const candidates = (row: Row) =>
      [...staff.values()]
        .filter((p) => eligible.has(p.userId) && (row.fillsPositionId == null || holds(p, row.fillsPositionId)))
        .map((p) => {
          const free = isFree(p.userId, row);
          const busy = shiftsThatDay(p.userId, row) > 0;
          const taken =
            p.userId !== row.userId && (existingInSlot.has(`${slotKey(row)}|${p.userId}`) || perSlot.has(`${slotKey(row)}|${p.userId}`));
          const notes = [
            free == null ? 'chưa đăng ký lịch rảnh' : free ? 'đã đăng ký rảnh' : 'không đăng ký rảnh',
            ...(taken ? ['đã ở trong ca này'] : busy ? ['đã có ca khác trong ngày'] : []),
          ];
          // Người rảnh và chưa bận lên đầu
          const rank = (taken ? 8 : 0) + (free === false ? 4 : 0) + (busy ? 2 : 0) + (free == null ? 1 : 0);
          return { rank, name: p.fullName, option: { value: String(p.userId), label: `${p.fullName} (${p.employeeCode})`, description: notes.join(' · '), disabled: taken } };
        })
        .sort((a, b) => a.rank - b.rank || a.name.localeCompare(b.name, 'vi'))
        .map((c) => c.option);

    const shown = preview.slots.filter((s) => s.proposed > 0 || s.shortages.length > 0);
    const days = [...new Set(shown.map((s) => s.workDate))];
    const full = preview.slots.length - shown.length;
    const dropped = rows.length - chosen.length;

    const minutes = new Map(shifts.map((s) => [s.id, s.workingMinutes]));
    const sumMinutes = (list: AutoAssignment[], userId: number) =>
      list.reduce((sum, a) => sum + (a.userId === userId ? (minutes.get(a.shiftId) ?? 0) : 0), 0);
    // Giờ đã có sẵn = tổng máy chủ tính trừ phần đề xuất; cộng lại phần đang được chọn
    const workload = preview.employees
      .map((e) => {
        const added = chosen.filter((r) => r.userId === e.userId).length;
        const hours = e.totalHours + (sumMinutes(chosen, e.userId) - sumMinutes(preview.assignments, e.userId)) / 60;
        return { ...e, count: e.existingShifts + added, hours: Math.round(hours * 100) / 100 };
      })
      .filter((e) => e.count > 0)
      .sort((a, b) => b.hours - a.hours || a.fullName.localeCompare(b.fullName, 'vi'));

    const slotView = (slot: AutoSlot) => {
      const mine = rows.filter((r) => slotKey(r) === slotKey(slot));
      const picked = mine.filter((r) => r.selected).length;
      return (
        <VStack key={slotKey(slot)} gap={2}>
          <HStack gap={2} vAlign="center" wrap="wrap">
            <Text weight="semibold" hasTabularNumbers>
              {slot.shiftCode} · {slot.startTime}–{slot.endTime}
            </Text>
            <Text type="supporting">
              Cần {slot.required} · đã có {slot.existing} · chọn thêm {picked}
            </Text>
            {slot.shortages.map((s) => (
              <Badge key={s.positionId ?? 'any'} tone="amber">
                Thiếu {s.missing} {s.positionTitle ?? 'người'}
              </Badge>
            ))}
            {picked < mine.length && <Badge tone="gray">Bỏ chọn {mine.length - picked}</Badge>}
          </HStack>
          {slot.shortages.map((s) => (
            <Text key={s.positionId ?? 'any'} type="supporting" as="p">
              Vì sao thiếu {s.positionTitle ?? 'người'}: {s.reasons.join('; ')}
            </Text>
          ))}
          {mine.map((row) => {
            const duplicate = row.selected && (perSlot.get(`${slotKey(row)}|${row.userId}`) ?? 0) > 1;
            return (
              <HStack key={row.key} gap={2} vAlign="center" wrap="wrap">
                <CheckboxInput
                  label={`Chọn ${row.fullName}, ca ${slot.shiftCode} ${dayLabel(row.workDate)}`}
                  isLabelHidden
                  value={row.selected}
                  onChange={(checked) => update(row.key, { selected: checked })}
                />
                <Selector
                  label={`Người làm ca ${slot.shiftCode} ${dayLabel(row.workDate)}`}
                  isLabelHidden
                  hasSearch
                  size="sm"
                  width={300}
                  isDisabled={!row.selected}
                  options={candidates(row)}
                  value={String(row.userId)}
                  onChange={(v) => v && assign(row, Number(v))}
                />
                {row.fillsPositionTitle && <Badge tone="gray">{row.fillsPositionTitle}</Badge>}
                {row.isSecondary && <Badge tone="purple">Kiêm nhiệm</Badge>}
                {!row.registered && <Badge tone="blue">Chưa đăng ký</Badge>}
                {row.selected && isFree(row.userId, row) === false && <Badge tone="amber">Ngoài lịch rảnh</Badge>}
                {row.selected && shiftsThatDay(row.userId, row) > 0 && <Badge tone="amber">Có ca khác trong ngày</Badge>}
                {duplicate && <Badge tone="red">Trùng người trong ca</Badge>}
              </HStack>
            );
          })}
        </VStack>
      );
    };

    return (
      <VStack gap={4}>
        {error && (
          <VStack ref={errorBox}>
            <ErrorList error={error} />
          </VStack>
        )}
        {preview.slots.length > 0 && (
          <HStack gap={2} vAlign="center" wrap="wrap">
            <Badge tone="gray">Cần {preview.requiredCount} lượt người</Badge>
            <Badge tone={rows.length > 0 ? 'blue' : 'gray'}>
              {rows.length > 0 ? `Chọn ${chosen.length}/${rows.length} đề xuất` : 'Không có đề xuất thêm'}
            </Badge>
            <Badge tone={preview.missingCount + dropped > 0 ? 'amber' : 'green'}>
              {preview.missingCount + dropped > 0 ? `Còn thiếu ${preview.missingCount + dropped}` : 'Đủ người'}
            </Badge>
            {full > 0 && <Text type="supporting">{full} ca đã đủ người nên không liệt kê.</Text>}
          </HStack>
        )}
        {preview.warnings.length > 0 && (
          <Banner
            status="warning"
            title={`Lưu ý trước khi lưu (${preview.warnings.length})`}
            description={
              <VStack gap={1}>
                {preview.warnings.map((w) => (
                  <Text key={w} size="sm">
                    • {w}
                  </Text>
                ))}
              </VStack>
            }
            collapsible={false}
          />
        )}
        {changed && (
          <Banner
            status="info"
            title="Bạn đã đổi người so với đề xuất"
            description="Khi lưu, hệ thống chặn trùng giờ, ngày nghỉ đã duyệt, vị trí không đảm nhiệm và quá số tối đa; không kiểm tra lại giờ nghỉ giữa hai ca, số ca mỗi ngày và giờ tuần."
            collapsible={false}
          />
        )}
        {hasDuplicate && <Banner status="error" title="Có ca đang chọn một người hai lần. Đổi người hoặc bỏ chọn một dòng." collapsible={false} />}

        {preview.slots.length === 0 ? (
          <EmptyState title="Không có ca nào cần người" description="Khai báo Định biên ca hoặc Định biên vị trí rồi tạo lại đề xuất." />
        ) : shown.length === 0 ? (
          <EmptyState title="Các ca đã đủ người" description="Tuần này không còn chỗ nào cần xếp thêm." />
        ) : (
          days.map((day) => {
            const slots = shown.filter((s) => s.workDate === day);
            const picked = chosen.filter((r) => r.workDate === day).length;
            const missing =
              slots.reduce((sum, s) => sum + s.shortages.reduce((n, x) => n + x.missing, 0), 0) +
              rows.filter((r) => r.workDate === day && !r.selected).length;
            return (
              <VStack key={day} gap={2}>
                <Divider />
                <Collapsible
                  trigger={
                    <HStack gap={2} vAlign="center" wrap="wrap">
                      <Text weight="bold">{dayLabel(day)}</Text>
                      <Text type="supporting">
                        chọn {picked}
                        {missing > 0 ? ` · thiếu ${missing}` : ''}
                      </Text>
                    </HStack>
                  }
                >
                  <VStack gap={4} paddingBlock={2}>
                    {slots.map(slotView)}
                  </VStack>
                </Collapsible>
              </VStack>
            );
          })
        )}

        {workload.length > 0 && (
          <VStack gap={2}>
            <Divider />
            <Collapsible defaultIsOpen={false} trigger={<Text weight="bold">Giờ làm trong tuần nếu lưu ({workload.length} người)</Text>}>
              <VStack gap={1} paddingBlock={2}>
                {workload.map((e) => (
                  <HStack key={e.userId} gap={2} hAlign="between">
                    <Text>
                      {e.fullName} ({e.employeeCode}){e.employmentType === 'part_time' ? ' · bán thời gian' : ''}
                    </Text>
                    <Text type="supporting" hasTabularNumbers>
                      {e.count} ca · {e.hours} giờ
                    </Text>
                  </HStack>
                ))}
              </VStack>
            </Collapsible>
          </VStack>
        )}
      </VStack>
    );
  })();

  return { view, loading, saving, count: chosen.length, canSave: chosen.length > 0 && !hasDuplicate, save, reload };
}
