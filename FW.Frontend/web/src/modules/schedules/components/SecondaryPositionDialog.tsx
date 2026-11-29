import { useEffect, useState } from 'react';
import { Button } from '@astryxdesign/core/Button';
import { CheckboxList, CheckboxListItem } from '@astryxdesign/core/CheckboxList';
import { Icon } from '@astryxdesign/core/Icon';
import { IconButton } from '@astryxdesign/core/IconButton';
import { Selector } from '@astryxdesign/core/Selector';
import { HStack, VStack } from '@astryxdesign/core/Stack';
import { Text } from '@astryxdesign/core/Text';
import { Pencil } from 'lucide-react';
import { Modal } from '@/components/ui/Modal';
import { ErrorList, type ErrorDetail } from '@/components/ui/Feedback';
import { staffPositionApi } from '@/services/schedulingApi';
import { getErrorDetail } from '@/services/apiClient';
import { useLookupStore } from '@/stores/lookupStore';
import { toast } from '@/stores/toastStore';
import type { StaffPosition } from '@/types/scheduling';

interface Props {
  open: boolean;
  /** Nhân sự đang làm việc của chi nhánh kèm chức vụ. */
  staff: StaffPosition[];
  onClose: () => void;
  /** Gọi sau khi lưu để trang nạp lại. */
  onChanged: () => void;
}

/** Chức vụ kiêm nhiệm: vị trí một người làm thay được ngoài chức vụ chính, dùng khi xếp vị trí cho ca. Không đổi cách tính lương. */
export function SecondaryPositionDialog({ open, staff, onClose, onChanged }: Props) {
  const positions = useLookupStore((s) => s.positions);
  const [userId, setUserId] = useState('');
  const [selected, setSelected] = useState<string[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<ErrorDetail | null>(null);

  const person = staff.find((p) => String(p.userId) === userId);
  const withSecondary = staff.filter((p) => p.secondary.length > 0);

  useEffect(() => {
    if (open) setUserId('');
  }, [open]);

  // Đổi người (hoặc nạp lại sau khi lưu): hiện đúng danh sách đang lưu của người đó
  useEffect(() => {
    setSelected(person?.secondary.map((p) => String(p.id)) ?? []);
    setError(null);
  }, [person]);

  const save = async () => {
    if (!person) return;
    setSaving(true);
    setError(null);
    try {
      const { message } = await staffPositionApi.setSecondary(person.userId, selected.map(Number));
      toast.success(message);
      onChanged();
    } catch (err) {
      setError(getErrorDetail(err));
    } finally {
      setSaving(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      size="md"
      purpose="form"
      title="Chức vụ kiêm nhiệm"
      description="Khai báo vị trí nhân viên làm thay được ngoài chức vụ chính. Lương vẫn tính như hiện tại."
      footer={
        <>
          <Button label="Đóng" variant="secondary" onClick={onClose} />
          <Button label="Lưu" variant="primary" isLoading={saving} isDisabled={!person} onClick={() => void save()} />
        </>
      }
    >
      {open && (
        <VStack gap={4}>
          <ErrorList error={error} />
          <Selector
            label="Nhân viên"
            hasSearch
            placeholder="Chọn nhân viên"
            options={staff.map((p) => ({ value: String(p.userId), label: `${p.fullName} (${p.employeeCode})` }))}
            value={userId}
            onChange={(v) => setUserId(v ?? '')}
          />
          {person && (
            <>
              <Text type="supporting">Chức vụ chính: {person.primary?.title ?? 'chưa gán'}</Text>
              <CheckboxList label="Làm thay được" value={selected} onChange={setSelected} density="compact">
                {positions
                  .filter((p) => p.id !== person.primary?.id)
                  .map((p) => (
                    <CheckboxListItem key={p.id} value={String(p.id)} label={p.title} />
                  ))}
              </CheckboxList>
            </>
          )}

          <VStack gap={2}>
            <Text type="label">Đang kiêm nhiệm ({withSecondary.length} người)</Text>
            {withSecondary.length === 0 ? (
              <Text type="supporting">Chưa có ai kiêm nhiệm — mỗi người chỉ được xếp theo chức vụ chính.</Text>
            ) : (
              withSecondary.map((p) => (
                <HStack key={p.userId} gap={2} vAlign="center" hAlign="between">
                  <VStack gap={0}>
                    <Text>
                      {p.fullName} ({p.employeeCode})
                    </Text>
                    <Text type="supporting">
                      {p.primary?.title ?? 'Chưa gán chức vụ chính'} · làm thay: {p.secondary.map((s) => s.title).join(', ')}
                    </Text>
                  </VStack>
                  <IconButton label={`Sửa kiêm nhiệm của ${p.fullName}`} tooltip="Sửa" variant="ghost" icon={<Icon icon={Pencil} size="sm" />} onClick={() => setUserId(String(p.userId))} />
                </HStack>
              ))
            )}
          </VStack>
        </VStack>
      )}
    </Modal>
  );
}
