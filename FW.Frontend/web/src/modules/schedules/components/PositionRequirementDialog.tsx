import { useCallback, useEffect, useMemo, useState } from 'react';
import { Button } from '@astryxdesign/core/Button';
import { DateInput } from '@astryxdesign/core/DateInput';
import { Grid } from '@astryxdesign/core/Grid';
import { Icon } from '@astryxdesign/core/Icon';
import { IconButton } from '@astryxdesign/core/IconButton';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Text } from '@astryxdesign/core/Text';
import { Pencil, Trash2 } from 'lucide-react';
import { Modal } from '@/components/ui/Modal';
import { ErrorList, Notice, type ErrorDetail } from '@/components/ui/Feedback';
import { positionRequirementApi } from '@/services/schedulingApi';
import { getErrorDetail } from '@/services/apiClient';
import { useLookupStore } from '@/stores/lookupStore';
import { toast } from '@/stores/toastStore';
import { formatDate, todayIso, type ISODateString } from '@/lib/format';
import { weekdayLabels } from '@/lib/dates';
import type { PositionRequirement, PositionScope, Shift } from '@/types/scheduling';

interface Props {
  open: boolean;
  branchId: number | undefined;
  /** Các ca của chi nhánh. */
  shifts: Shift[];
  onClose: () => void;
  /** Gọi sau khi lưu / bỏ để lưới nạp lại định biên. */
  onChanged: () => void;
}

const scopeOptions = [
  { value: 'default', label: 'Mọi ngày (mặc định)' },
  { value: 'weekday', label: 'Mọi tuần, theo thứ' },
  { value: 'date', label: 'Một ngày cụ thể' },
];
const weekdayOptions = weekdayLabels.map((label, i) => ({ value: String(i + 1), label }));

const scopeLabel = (r: PositionRequirement) =>
  r.scope === 'default' ? 'Mọi ngày' : r.scope === 'date' && r.date ? formatDate(r.date) : `Mọi ${weekdayLabels[(r.dayOfWeek ?? 1) - 1]} hằng tuần`;

const peopleLabel = (r: PositionRequirement) =>
  r.total === 0 ? 'Không cần theo vị trí' : r.positions.filter((p) => p.headcount > 0).map((p) => `${p.positionTitle}: ${p.headcount}`).join(', ');

/**
 * Định biên theo vị trí: mỗi ca cần bao nhiêu người cho từng chức vụ. Bộ cho một ngày thay hẳn bộ theo thứ, bộ theo thứ thay hẳn
 * bộ mọi ngày (không cộng dồn). Số người tối thiểu của ca được tính ít nhất bằng tổng các vị trí.
 */
export function PositionRequirementDialog({ open, branchId, shifts, onClose, onChanged }: Props) {
  const positions = useLookupStore((s) => s.positions);
  const [rules, setRules] = useState<PositionRequirement[]>([]);
  const [shiftId, setShiftId] = useState('');
  const [scope, setScope] = useState<PositionScope>('default');
  const [date, setDate] = useState<ISODateString>(todayIso() as ISODateString);
  const [dayOfWeek, setDayOfWeek] = useState('6');
  const [counts, setCounts] = useState<Record<number, number | null>>({});
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);

  const shift = shifts.find((s) => String(s.id) === shiftId);

  const loadRules = useCallback(async () => {
    if (!branchId) return;
    try {
      setRules((await positionRequirementApi.list(branchId)).data);
    } catch (err) {
      setRules([]);
      setError(getErrorDetail(err));
    }
  }, [branchId]);

  useEffect(() => {
    if (!open) return;
    setError(null);
    setScope('default');
    setRules([]);
    setShiftId(shifts[0] ? String(shifts[0].id) : '');
    void loadRules();
  }, [open, shifts, loadRules]);

  const matches = useCallback(
    (r: PositionRequirement) =>
      String(r.shiftId) === shiftId &&
      r.scope === scope &&
      (scope === 'default' || (scope === 'date' ? r.date === date : String(r.dayOfWeek) === dayOfWeek)),
    [shiftId, scope, date, dayOfWeek],
  );
  const existing = useMemo(() => rules.find(matches), [rules, matches]);

  // Ô đã đặt thì hiện đúng số đang lưu; ngoại lệ mới thì điền sẵn theo bộ mọi ngày để chỉ cần sửa số
  useEffect(() => {
    const source = existing ?? (scope === 'default' ? undefined : rules.find((r) => String(r.shiftId) === shiftId && r.scope === 'default'));
    setCounts(Object.fromEntries((source?.positions ?? []).map((p) => [p.positionId, p.headcount])));
    setError(null);
  }, [existing, rules, shiftId, scope]);

  const total = Object.values(counts).reduce<number>((sum, n) => sum + (n ?? 0), 0);

  const save = async () => {
    if (!shiftId) return setError({ message: 'Vui lòng chọn ca.', errors: [] });
    const items = Object.entries(counts).flatMap(([id, n]) => (n == null ? [] : [{ positionId: Number(id), headcount: n }]));
    if (items.length === 0) return setError({ message: 'Nhập số người cho ít nhất một chức vụ.', errors: [] });
    setSaving(true);
    setError(null);
    try {
      const { message } = await positionRequirementApi.save({
        branchId,
        shiftId: Number(shiftId),
        scope,
        date: scope === 'date' ? date : undefined,
        dayOfWeek: scope === 'weekday' ? Number(dayOfWeek) : undefined,
        positions: items,
      });
      toast.success(message);
      onChanged();
      await loadRules();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setSaving(false);
    }
  };

  const edit = (r: PositionRequirement) => {
    setShiftId(String(r.shiftId));
    setScope(r.scope);
    if (r.date) setDate(r.date as ISODateString);
    if (r.dayOfWeek) setDayOfWeek(String(r.dayOfWeek));
  };

  const remove = async (r: PositionRequirement) => {
    try {
      const { message } = await positionRequirementApi.remove({
        branchId,
        shiftId: r.shiftId,
        scope: r.scope,
        date: r.date ?? undefined,
        dayOfWeek: r.dayOfWeek ?? undefined,
      });
      toast.success(message);
      onChanged();
      await loadRules();
    } catch (err) {
      setError(getErrorDetail(err));
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      size="lg"
      purpose="form"
      title="Định biên theo vị trí"
      description="Mỗi ca cần bao nhiêu người cho từng chức vụ. Bộ theo ngày thay hẳn bộ theo thứ, bộ theo thứ thay hẳn bộ mọi ngày."
      footer={
        <>
          <Button label="Đóng" variant="secondary" onClick={onClose} />
          <Button label={existing ? 'Cập nhật' : 'Lưu'} variant="primary" isLoading={saving} onClick={() => void save()} />
        </>
      }
    >
      {open && (
        <VStack gap={4}>
          <ErrorList error={error} />
          {shifts.length === 0 ? (
            <Notice status="warning" title="Chi nhánh chưa có ca nào" description="Vào trang Khung ca làm việc để tạo ca trước." />
          ) : (
            <>
              <Grid columns={{ minWidth: 220, max: 3 }} gap={4}>
                <Selector
                  label="Ca"
                  hasSearch
                  options={shifts.map((s) => ({ value: String(s.id), label: `${s.name} (${s.shiftCode}) · ${s.startTime}–${s.endTime}` }))}
                  value={shiftId}
                  onChange={(v) => v && setShiftId(v)}
                />
                <Selector label="Áp dụng cho" options={scopeOptions} value={scope} onChange={(v) => v && setScope(v as PositionScope)} />
                {scope === 'date' && <DateInput label="Ngày" isRequired value={date} onChange={(v) => v && setDate(v)} format="date" />}
                {scope === 'weekday' && <Selector label="Thứ trong tuần" options={weekdayOptions} value={dayOfWeek} onChange={(v) => v && setDayOfWeek(v)} />}
              </Grid>

              <VStack gap={2}>
                <Text type="label">Số người cần cho từng chức vụ</Text>
                <Grid columns={{ minWidth: 220, max: 3 }} gap={3}>
                  {positions.map((p) => (
                    <NumberInput
                      key={p.id}
                      label={p.title}
                      units="người"
                      min={0}
                      max={100}
                      isIntegerOnly
                      hasClear
                      placeholder="Không khai báo"
                      value={counts[p.id] ?? null}
                      onChange={(v) => setCounts((c) => ({ ...c, [p.id]: v ?? null }))}
                    />
                  ))}
                </Grid>
                <Text type="supporting">
                  Tổng {total} người{shift?.maxStaff != null ? ` · số tối đa mặc định của ca là ${shift.maxStaff}` : ''}. Số tối thiểu của ca được tính ít nhất bằng tổng này.
                </Text>
              </VStack>
            </>
          )}

          <VStack gap={2}>
            <Text type="label">Đang đặt ({rules.length})</Text>
            {rules.length === 0 ? (
              <Text type="supporting">Chưa khai báo — các ca chỉ tính tổng số người.</Text>
            ) : (
              rules.map((r) => {
                const label = `${r.shiftCode} · ${scopeLabel(r)}`;
                return (
                  <HStack key={`${r.shiftId}|${r.scope}|${r.date ?? r.dayOfWeek ?? ''}`} gap={2} vAlign="center" hAlign="between">
                    <VStack gap={0}>
                      <Text>{label}</Text>
                      <Text type="supporting">{peopleLabel(r)}</Text>
                    </VStack>
                    <HStack gap={1}>
                      <IconButton label={`Sửa ${label}`} tooltip="Sửa" variant="ghost" icon={<Icon icon={Pencil} size="sm" />} onClick={() => edit(r)} />
                      <IconButton label={`Bỏ ${label}`} tooltip="Bỏ" variant="ghost" icon={<Icon icon={Trash2} size="sm" />} onClick={() => void remove(r)} />
                    </HStack>
                  </HStack>
                );
              })
            )}
          </VStack>
        </VStack>
      )}
    </Modal>
  );
}
