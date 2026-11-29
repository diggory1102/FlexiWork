import { useEffect, useState } from 'react';
import { Button } from '@astryxdesign/core/Button';
import { Grid } from '@astryxdesign/core/Grid';
import { NumberInput } from '@astryxdesign/core/NumberInput';
import { Selector } from '@astryxdesign/core/Selector';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Text } from '@astryxdesign/core/Text';
import { TimeInput, type ISOTimeString } from '@astryxdesign/core/TimeInput';
import { Modal } from '@/components/ui/Modal';
import { ErrorList, Spinner, type ErrorDetail } from '@/components/ui/Feedback';
import { schedulingSettingsApi } from '@/services/schedulingApi';
import { getErrorDetail } from '@/services/apiClient';
import { toast } from '@/stores/toastStore';
import { weekdayLabels } from '@/lib/dates';
import type { SchedulingSettings } from '@/types/scheduling';

interface Props {
  open: boolean;
  onClose: () => void;
  /** Gọi sau khi lưu để màn hình nạp lại hạn đăng ký. */
  onSaved: () => void;
}

const weekdayOptions = weekdayLabels.map((label, i) => ({ value: String(i + 1), label }));

/** Hạn đăng ký lịch rảnh và giới hạn khi tự phân ca — áp dụng cho toàn công ty (Admin / HR). */
export function SchedulingSettingsDialog({ open, onClose, onSaved }: Props) {
  const [form, setForm] = useState<SchedulingSettings | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);

  useEffect(() => {
    if (!open) return;
    setForm(null);
    setError(null);
    let current = true;
    schedulingSettingsApi
      .get()
      .then(({ data }) => current && setForm(data))
      .catch((err) => current && setError(getErrorDetail(err)));
    return () => {
      current = false;
    };
  }, [open]);

  const set = <K extends keyof SchedulingSettings>(key: K, value: SchedulingSettings[K]) =>
    setForm((f) => (f ? { ...f, [key]: value } : f));

  const save = async () => {
    if (!form) return;
    setSaving(true);
    setError(null);
    try {
      const { message } = await schedulingSettingsApi.update(form);
      toast.success(message);
      onSaved();
      onClose();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setSaving(false);
    }
  };

  const number = (key: 'maxShiftsPerDay' | 'partTimeMaxWeeklyHours' | 'minRestHours', label: string, units: string, min: number, max: number) => (
    <NumberInput
      label={label}
      units={units}
      min={min}
      max={max}
      isIntegerOnly
      value={form![key]}
      onChange={(v) => v != null && set(key, v)}
    />
  );

  return (
    <Modal
      open={open}
      onClose={onClose}
      size="md"
      purpose="form"
      title="Cài đặt xếp lịch"
      description="Áp dụng cho mọi chi nhánh."
      footer={
        <>
          <Button label="Đóng" variant="secondary" onClick={onClose} />
          <Button label="Lưu cài đặt" variant="primary" isLoading={saving} isDisabled={!form} onClick={() => void save()} />
        </>
      }
    >
      {open && (
        <VStack gap={4}>
          <ErrorList error={error} />
          {!form ? (
            !error && (
              <HStack hAlign="center" padding={6}>
                <Spinner />
              </HStack>
            )
          ) : (
            <>
              <VStack gap={2}>
                <Text type="label">Hạn đăng ký lịch rảnh (thuộc tuần liền trước tuần được đăng ký)</Text>
                <Grid columns={{ minWidth: 200, max: 2 }} gap={3}>
                  <Selector
                    label="Thứ hết hạn"
                    options={weekdayOptions}
                    value={String(form.availabilityDeadlineDay)}
                    onChange={(v) => v && set('availabilityDeadlineDay', Number(v))}
                  />
                  <TimeInput
                    label="Giờ hết hạn"
                    isRequired
                    hourFormat="24h"
                    value={form.availabilityDeadlineTime as ISOTimeString}
                    onChange={(v) => v && set('availabilityDeadlineTime', v.slice(0, 5))}
                  />
                </Grid>
              </VStack>
              <VStack gap={2}>
                <Text type="label">Giới hạn khi tự phân ca</Text>
                <Grid columns={{ minWidth: 200, max: 2 }} gap={3}>
                  {number('maxShiftsPerDay', 'Số ca tối đa mỗi ngày', 'ca', 1, 3)}
                  {number('partTimeMaxWeeklyHours', 'Bán thời gian: giờ tối đa mỗi tuần', 'giờ', 1, 72)}
                  {number('minRestHours', 'Nghỉ tối thiểu giữa hai ca', 'giờ', 0, 16)}
                </Grid>
                <Text type="supporting" as="p">
                  Các giới hạn này chỉ áp dụng khi hệ thống đề xuất; xếp tay không bị chặn theo chúng.
                </Text>
              </VStack>
            </>
          )}
        </VStack>
      )}
    </Modal>
  );
}
