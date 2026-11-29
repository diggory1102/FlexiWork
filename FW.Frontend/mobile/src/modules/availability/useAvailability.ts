import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { availabilityApi } from '@/services/availabilityApi';
import { getErrorMessage } from '@/services/apiClient';
import { addDays } from '@/lib/dates';
import { notify } from '@/lib/dialog';
import type { AvailabilitySlot, MyAvailability } from '@/types/availability';

export const slotKey = (date: string, shiftId: number) => `${date}|${shiftId}`;

const toKeys = (slots: AvailabilitySlot[]) => new Set(slots.map((s) => slotKey(s.date, s.shiftId)));

const sameKeys = (a: Set<string>, b: Set<string>) => a.size === b.size && [...a].every((k) => b.has(k));

/** ViewModel của màn Lịch rảnh: tải một tuần, giữ các ô đang chọn và gửi lên máy chủ. */
export function useAvailability() {
  /** undefined = để máy chủ chọn tuần sớm nhất còn đăng ký được. */
  const [week, setWeek] = useState<string | undefined>(undefined);
  const [data, setData] = useState<MyAvailability | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [copying, setCopying] = useState(false);
  /** Chuyển tuần liên tục: chỉ nhận kết quả của lần tải mới nhất. */
  const latest = useRef(0);

  const apply = useCallback((next: MyAvailability) => {
    setData(next);
    setSelected(toKeys(next.slots));
  }, []);

  const load = useCallback(async () => {
    const id = ++latest.current;
    setLoading(true);
    try {
      const res = await availabilityApi.mine(week);
      if (id !== latest.current) return;
      apply(res.data);
      setError(null);
    } catch (err) {
      if (id === latest.current) setError(getErrorMessage(err));
    } finally {
      if (id === latest.current) setLoading(false);
    }
  }, [week, apply]);

  useEffect(() => {
    void load();
  }, [load]);

  const dirty = useMemo(() => !!data && !sameKeys(selected, toKeys(data.slots)), [data, selected]);

  const toggle = (keys: string[], on: boolean) =>
    setSelected((current) => {
      const next = new Set(current);
      for (const key of keys) {
        if (on) next.add(key);
        else next.delete(key);
      }
      return next;
    });

  /** Điền lại theo các ô của tuần liền trước (cùng thứ, cùng ca); chưa gửi cho tới khi bấm nút gửi. */
  const copyPreviousWeek = async () => {
    if (!data) return;
    const id = latest.current;
    setCopying(true);
    try {
      const { data: previous } = await availabilityApi.mine(addDays(data.weekStart, -7));
      if (id !== latest.current) return;
      if (!previous.submitted) return notify('Tuần liền trước bạn chưa gửi lịch rảnh nên không có gì để chép.');
      const shiftIds = new Set(data.shifts.map((s) => s.id));
      setSelected(toKeys(previous.slots.filter((s) => shiftIds.has(s.shiftId)).map((s) => ({ ...s, date: addDays(s.date, 7) }))));
    } catch (err) {
      notify(getErrorMessage(err));
    } finally {
      setCopying(false);
    }
  };

  const save = async () => {
    if (!data) return;
    const id = latest.current;
    setSaving(true);
    try {
      const slots = [...selected].map((key) => {
        const [date, shiftId] = key.split('|');
        return { date, shiftId: Number(shiftId) };
      });
      const res = await availabilityApi.save(data.weekStart, slots);
      if (id === latest.current) apply(res.data);
      notify(res.message);
    } catch (err) {
      notify(getErrorMessage(err));
      // Có thể vừa hết hạn: tải lại để màn hình khóa đúng
      if (id === latest.current) void load();
    } finally {
      setSaving(false);
    }
  };

  return { data, selected, loading, error, saving, copying, dirty, setWeek, toggle, copyPreviousWeek, save, retry: load };
}
