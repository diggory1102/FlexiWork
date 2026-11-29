import { useEffect, useMemo, useState } from 'react';
import { Button } from '@astryxdesign/core/Button';
import { CheckboxList, CheckboxListItem } from '@astryxdesign/core/CheckboxList';
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList';
import { ScrollableArea } from '@astryxdesign/core/ScrollableArea';
import { Selector } from '@astryxdesign/core/Selector';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Text } from '@astryxdesign/core/Text';
import { Token } from '@astryxdesign/core/Token';
import { Tokenizer } from '@astryxdesign/core/Tokenizer';
import { Modal } from '@/components/ui/Modal';
import { ErrorList, Notice, type ErrorDetail } from '@/components/ui/Feedback';
import { scheduleApi } from '@/services/schedulingApi';
import { getErrorDetail } from '@/services/apiClient';
import { toast } from '@/stores/toastStore';
import { formatDate } from '@/lib/format';
import { formatDayMonth, formatMinutes, weekdayLabels } from '@/lib/dates';
import { matchesSearch } from '@/lib/search';
import type { EmployeeAvailability, Schedule, ScheduleItem, Shift, StaffPosition } from '@/types/scheduling';
import { scheduleColor, scheduleStateLabel, shiftLabel } from '../scheduleUi';
import type { GridEmployee } from './ScheduleGrid';

/** Gửi danh sách ca (bản nháp); lỗi xung đột hiển thị từng dòng trong hộp thoại. */
function useCreateSchedules(branchId: number | undefined, onSaved: () => void, onClose: () => void) {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);

  const submit = async (items: ScheduleItem[]) => {
    if (items.length === 0) return setError({ message: 'Chưa chọn ca nào để xếp.', errors: [] });
    setSaving(true);
    setError(null);
    try {
      const { message } = await scheduleApi.create(branchId, items);
      toast.success(message);
      onSaved();
      onClose();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setSaving(false);
    }
  };

  return { saving, error, setError, submit };
}

/** Giá trị rỗng = theo chức vụ chính (không ghi vị trí riêng lên ca). */
const positionOptions = (staff: StaffPosition) => [
  { value: '', label: staff.primary ? `${staff.primary.title} (chức vụ chính)` : 'Không ghi vị trí' },
  ...staff.secondary.map((p) => ({ value: String(p.id), label: `${p.title} (kiêm nhiệm)` })),
];

// =============================================================================
// Xếp ca cho một nhân viên trong một ngày (bấm "+" trên ô lưới)
// =============================================================================

interface AddShiftProps {
  target: { employee: GridEmployee; day: string } | null;
  branchId: number | undefined;
  shifts: Shift[];
  existing: Schedule[];
  /** Chức vụ của người được xếp; có kiêm nhiệm thì chọn được vị trí. */
  staff?: StaffPosition;
  /** Lịch rảnh tuần đang xem của người được xếp. */
  availability?: EmployeeAvailability;
  onClose: () => void;
  onSaved: () => void;
}

export function AddShiftModal({ target, branchId, shifts, existing, staff, availability, onClose, onSaved }: AddShiftProps) {
  const [selected, setSelected] = useState<string[]>([]);
  const [position, setPosition] = useState('');
  const { saving, error, setError, submit } = useCreateSchedules(branchId, onSaved, onClose);

  useEffect(() => {
    setSelected([]);
    setPosition('');
    setError(null);
  }, [target, setError]);

  if (!target) return null;
  const { employee, day } = target;
  const freeNote = (shiftId: number) => {
    if (!availability?.submitted) return '';
    return availability.slots.some((s) => s.date === day && s.shiftId === shiftId) ? ' · đã đăng ký rảnh' : ' · không đăng ký rảnh';
  };

  return (
    <Modal
      open
      onClose={onClose}
      title={`Xếp ca cho ${employee.fullName}`}
      description={`${weekdayLabels[(new Date(`${day}T00:00:00Z`).getUTCDay() + 6) % 7]}, ${formatDate(day)} — chọn một hoặc nhiều ca (ca gãy: chọn hai ca nối tiếp).`}
      footer={
        <>
          <Button label="Hủy" variant="secondary" onClick={onClose} />
          <Button
            label={selected.length > 1 ? `Xếp ${selected.length} ca` : 'Xếp ca'}
            variant="primary"
            isLoading={saving}
            onClick={() =>
              submit(
                selected.map((id) => ({
                  userId: employee.id,
                  shiftId: Number(id),
                  workDate: day,
                  positionId: position ? Number(position) : undefined,
                })),
              )
            }
          />
        </>
      }
    >
      <VStack gap={4}>
        <ErrorList error={error} />
        {existing.length > 0 && (
          <VStack gap={1}>
            <Text type="label">Đã có trong ngày</Text>
            <HStack gap={1} wrap="wrap">
              {existing.map((s) => (
                <Token key={s.id} size="sm" color={scheduleColor(s)} label={`${s.shiftCode} · ${s.startTime}–${s.endTime}`} />
              ))}
            </HStack>
          </VStack>
        )}
        {availability && !availability.submitted && <Notice status="info" title="Nhân viên chưa đăng ký lịch rảnh tuần này" />}
        {staff && staff.secondary.length > 0 && (
          <Selector label="Vị trí trong ca" options={positionOptions(staff)} value={position} onChange={(v) => setPosition(v ?? '')} />
        )}
        {shifts.length === 0 ? (
          <Notice status="warning" title="Chi nhánh chưa có ca nào để xếp" description="Vào trang Khung ca làm việc để tạo ca." />
        ) : (
          <ScrollableArea label="Danh sách ca" height={shifts.length > 5 ? 340 : undefined}>
            <CheckboxList label="Ca làm việc" value={selected} onChange={setSelected} hasDividers>
              {shifts.map((s) => (
                <CheckboxListItem
                  key={s.id}
                  value={String(s.id)}
                  label={`${s.name} (${s.shiftCode})`}
                  description={`${s.startTime} – ${s.endTime}${s.isCrossDay ? ' hôm sau' : ''} · làm ${formatMinutes(s.workingMinutes)}${freeNote(s.id)}`}
                />
              ))}
            </CheckboxList>
          </ScrollableArea>
        )}
      </VStack>
    </Modal>
  );
}

// =============================================================================
// Xếp nhanh: nhiều nhân viên × một ca × nhiều ngày trong tuần
// =============================================================================

interface QuickProps {
  open: boolean;
  branchId: number | undefined;
  days: string[];
  today: string;
  employees: GridEmployee[];
  shifts: Shift[];
  onClose: () => void;
  onSaved: () => void;
}

export function QuickScheduleModal({ open, branchId, days, today, employees, shifts, onClose, onSaved }: QuickProps) {
  const [userIds, setUserIds] = useState<string[]>([]);
  const [shiftId, setShiftId] = useState<string>('');
  const [selectedDays, setSelectedDays] = useState<string[]>([]);
  const { saving, error, setError, submit } = useCreateSchedules(branchId, onSaved, onClose);

  const futureDays = useMemo(() => days.filter((d) => d >= today), [days, today]);
  const employeeItems = useMemo(() => employees.map((e) => ({ id: String(e.id), label: `${e.fullName} (${e.employeeCode})` })), [employees]);
  const employeeSource = useMemo(
    () => ({
      search: (query: string) => employeeItems.filter((item) => matchesSearch(query, item.label)),
      bootstrap: () => employeeItems,
    }),
    [employeeItems],
  );

  useEffect(() => {
    if (!open) return;
    setUserIds([]);
    setShiftId(shifts[0] ? String(shifts[0].id) : '');
    // Mặc định: các ngày làm việc T2–T6 còn lại của tuần; cuối tuần thì chọn các ngày còn lại
    const weekdays = days.filter((d, i) => i < 5 && d >= today);
    setSelectedDays(weekdays.length > 0 ? weekdays : futureDays);
    setError(null);
  }, [open, shifts, days, today, futureDays, setError]);

  const count = userIds.length * selectedDays.length;

  return (
    <Modal
      open={open}
      onClose={onClose}
      size="md"
      purpose="form"
      title="Xếp nhanh trong tuần"
      description="Xếp một ca cho nhiều nhân viên vào nhiều ngày cùng lúc. Lịch tạo ra là bản nháp."
      footer={
        <>
          <Button label="Hủy" variant="secondary" onClick={onClose} />
          <Button
            label={count > 0 ? `Xếp ${count} ca` : 'Xếp ca'}
            variant="primary"
            isLoading={saving}
            isDisabled={!shiftId}
            onClick={() =>
              submit(userIds.flatMap((u) => selectedDays.map((d) => ({ userId: Number(u), shiftId: Number(shiftId), workDate: d }))))
            }
          />
        </>
      }
    >
      <VStack gap={4}>
        <ErrorList error={error} />
        <Tokenizer
          label="Nhân viên"
          description={userIds.length > 0 ? `Đã chọn ${userIds.length} nhân viên` : 'Gõ tên (có dấu hoặc không dấu) hoặc mã nhân viên để tìm.'}
          placeholder="Tìm và chọn nhân viên"
          searchSource={employeeSource}
          value={employeeItems.filter((item) => userIds.includes(item.id))}
          onChange={(items) => setUserIds(items.map((item) => item.id))}
          hasEntriesOnFocus
          hasClear
          debounceMs={0}
          maxMenuItems={employeeItems.length}
          emptySearchText="Không tìm thấy nhân viên"
        />
        <Selector
          label="Ca làm việc"
          hasSearch
          options={shifts.map((s) => ({ value: String(s.id), label: `${s.name} — ${shiftLabel(s)}` }))}
          value={shiftId}
          onChange={(v) => setShiftId(v ?? '')}
          placeholder="Chọn ca"
        />
        <CheckboxList label="Các ngày" value={selectedDays} onChange={setSelectedDays} density="compact">
          {days.map((d, i) => (
            <CheckboxListItem
              key={d}
              value={d}
              label={`${weekdayLabels[i]}, ${formatDayMonth(d)}`}
              isDisabled={d < today}
              description={d < today ? 'Ngày đã qua' : undefined}
            />
          ))}
        </CheckboxList>
      </VStack>
    </Modal>
  );
}

// =============================================================================
// Chi tiết một ca đã xếp: xóa nháp / hủy ca đã công bố
// =============================================================================

interface DetailProps {
  schedule: Schedule | null;
  today: string;
  staff?: StaffPosition;
  onClose: () => void;
  onChanged: () => void;
}

export function ScheduleDetailModal({ schedule, today, staff, onClose, onChanged }: DetailProps) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);
  const [position, setPosition] = useState('');
  // Vị trí đang lưu trên ca, quy về cùng giá trị với ô chọn
  const current = schedule?.positionId == null || schedule.positionId === staff?.primary?.id ? '' : String(schedule.positionId);

  useEffect(() => setError(null), [schedule]);
  useEffect(() => setPosition(current), [schedule, current]);
  if (!schedule) return null;

  const canDelete = !schedule.isPublished;
  const canCancel = schedule.isPublished && schedule.status === 'scheduled' && schedule.workDate >= today;
  const canChangePosition =
    !!staff && (staff.secondary.length > 0 || current !== '') && schedule.status === 'scheduled' && schedule.workDate >= today;

  const savePosition = async () => {
    setBusy(true);
    setError(null);
    try {
      const { message } = await scheduleApi.setPosition(schedule.id, position ? Number(position) : null);
      toast.success(message);
      onChanged();
      onClose();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    setBusy(true);
    setError(null);
    try {
      const { message } = await scheduleApi.remove(schedule.id);
      toast.success(message);
      onChanged();
      onClose();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setBusy(false);
    }
  };

  const rows: [string, string][] = [
    ['Nhân viên', `${schedule.fullName} (${schedule.employeeCode})`],
    ['Ngày làm', formatDate(schedule.workDate)],
    ['Ca', `${schedule.shiftName} (${schedule.shiftCode})`],
    ['Giờ', `${schedule.startTime} – ${schedule.endTime}${schedule.isCrossDay ? ' sáng hôm sau' : ''}`],
    ['Trạng thái', scheduleStateLabel(schedule)],
    ['Vị trí', schedule.positionTitle ?? 'Chưa có chức vụ'],
  ];

  return (
    <Modal
      open
      onClose={onClose}
      size="sm"
      title="Chi tiết ca làm việc"
      footer={
        <>
          <Button label="Đóng" variant="secondary" onClick={onClose} />
          {canDelete && <Button label="Xóa ca nháp" variant="destructive" isLoading={busy} onClick={remove} />}
          {canCancel && <Button label="Hủy ca" variant="destructive" isLoading={busy} onClick={remove} />}
          {canChangePosition && position !== current && <Button label="Lưu vị trí" variant="primary" isLoading={busy} onClick={savePosition} />}
        </>
      }
    >
      <VStack gap={3}>
        <ErrorList error={error} />
        <MetadataList label={{ width: 96 }}>
          {rows.map(([label, value]) => (
            <MetadataListItem key={label} label={label}>
              {value}
            </MetadataListItem>
          ))}
        </MetadataList>
        {canChangePosition && (
          <Selector
            label="Đổi vị trí trong ca"
            options={[
              ...positionOptions(staff),
              // Vị trí đã ghi trước đây nhưng người này không còn kiêm nhiệm: vẫn hiện để biết đang là gì
              ...(current && !staff.secondary.some((p) => String(p.id) === current)
                ? [{ value: current, label: schedule.positionTitle ?? 'Vị trí cũ', disabled: true }]
                : []),
            ]}
            value={position}
            onChange={(v) => setPosition(v ?? '')}
          />
        )}
        {canCancel && (
          <Text type="supporting" as="p">
            Ca đã công bố: hủy ca sẽ giữ lại bản ghi (hiện "đã hủy") để nhân viên biết và để đối soát công.
          </Text>
        )}
      </VStack>
    </Modal>
  );
}
