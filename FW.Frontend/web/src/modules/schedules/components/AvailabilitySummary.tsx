import { Banner } from '@astryxdesign/core/Banner';
import { formatDateTime } from '@/lib/format';
import type { BranchAvailability } from '@/types/scheduling';

const MAX_NAMES = 15;

/** Tình hình đăng ký lịch rảnh của tuần đang xem: bao nhiêu người đã nộp, ai chưa, còn nhận hay đã khóa. */
export function AvailabilitySummary({ availability }: { availability: BranchAvailability }) {
  const { employees, submittedCount, isClosed, deadline } = availability;
  const missing = employees.filter((e) => !e.submitted);
  const names = missing.slice(0, MAX_NAMES).map((e) => `${e.fullName} (${e.employeeCode})`);
  const rest = missing.length - names.length;
  const state = isClosed ? `đã khóa lúc ${formatDateTime(deadline)}` : `còn nhận đến ${formatDateTime(deadline)}`;

  return (
    <Banner
      status={missing.length === 0 ? 'success' : isClosed ? 'warning' : 'info'}
      title={`Lịch rảnh: ${submittedCount}/${employees.length} người đã đăng ký · ${state}`}
      description={
        <>
          {missing.length > 0 && `Chưa đăng ký: ${names.join(', ')}${rest > 0 ? ` và ${rest} người khác` : ''}. `}
          Trên lưới: nền xanh là ngày có đăng ký ca rảnh, nền xám là bận, không tô là chưa đăng ký.
        </>
      }
      collapsible={false}
    />
  );
}
