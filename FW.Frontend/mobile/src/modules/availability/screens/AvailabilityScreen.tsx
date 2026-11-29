import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { Ionicons } from '@expo/vector-icons';
import { SafeAreaView } from 'react-native-safe-area-context';
import { Badge, Card, Notice } from '@/components/ui/Feedback';
import { Button } from '@/components/ui/Button';
import { addDays, formatDayMonth, startOfWeek, todayIso, weekDays, weekdayIndex, weekdayLabels } from '@/lib/dates';
import { confirmAction } from '@/lib/dialog';
import { colors, radius } from '@/theme';
import type { AvailabilityShift } from '@/types/availability';
import { slotKey, useAvailability } from '../useAvailability';

/** Máy chủ cho đăng ký trước tối đa 4 tuần. */
const MAX_WEEKS_AHEAD = 4;

/** "2026-12-03T12:00:00" → "12:00 Thứ 5, 03/12" (giữ nguyên giờ máy chủ, không đổi múi giờ). */
function deadlineLabel(value: string) {
  const date = value.slice(0, 10);
  return `${value.slice(11, 16)} ${weekdayLabels[weekdayIndex(date)]}, ${formatDayMonth(date)}`;
}

/**
 * Đăng ký lịch rảnh theo tuần: tích các ca mình làm được rồi gửi trước hạn. Quá hạn chỉ xem được;
 * có việc đột xuất thì dùng đơn nghỉ hoặc đơn đổi ca.
 */
export function AvailabilityScreen() {
  const vm = useAvailability();
  const { data } = vm;
  const thisWeek = startOfWeek(todayIso());

  const changeWeek = (offset: number) => {
    if (!data) return;
    const go = () => vm.setWeek(addDays(data.weekStart, offset));
    if (vm.dirty) confirmAction('Bỏ thay đổi?', 'Bạn chưa gửi các ca vừa chọn của tuần này.', 'Chuyển tuần', go, true);
    else go();
  };

  const submit = () => {
    if (vm.selected.size > 0) return void vm.save();
    confirmAction('Bận cả tuần?', 'Bạn không chọn ca nào, Quản lý sẽ hiểu là bạn bận cả tuần.', 'Gửi', () => void vm.save());
  };

  if (!data) {
    return (
      <View style={styles.center}>
        {vm.error ? (
          <View style={styles.errorBox}>
            <Notice tone="danger" message={vm.error} />
            <Button title="Thử lại" variant="secondary" onPress={() => void vm.retry()} />
          </View>
        ) : (
          <ActivityIndicator color={colors.primary} />
        )}
      </View>
    );
  }

  const canGoBack = data.weekStart > thisWeek;
  const canGoNext = data.weekStart < addDays(thisWeek, MAX_WEEKS_AHEAD * 7);
  const editable = data.canEdit && data.shifts.length > 0;
  const allKeys = weekDays(data.weekStart).flatMap((day) => data.shifts.map((s) => slotKey(day, s.id)));

  return (
    <SafeAreaView edges={['bottom']} style={styles.screen}>
      <ScrollView contentContainerStyle={styles.content}>
        <View style={styles.weekBar}>
          <WeekButton icon="chevron-back" label="Tuần trước" disabled={!canGoBack || vm.loading} onPress={() => changeWeek(-7)} />
          <View style={styles.weekInfo}>
            <Text style={styles.weekLabel}>{data.weekStart === thisWeek ? 'Tuần này' : data.weekStart === addDays(thisWeek, 7) ? 'Tuần sau' : 'Tuần'}</Text>
            <Text style={styles.weekRange}>
              {formatDayMonth(data.weekStart)} – {formatDayMonth(data.weekEnd)}
            </Text>
          </View>
          <WeekButton icon="chevron-forward" label="Tuần sau" disabled={!canGoNext || vm.loading} onPress={() => changeWeek(7)} />
        </View>

        {vm.loading ? (
          <ActivityIndicator color={colors.primary} style={styles.loading} />
        ) : vm.error ? (
          <View style={styles.errorBox}>
            <Notice tone="danger" message={vm.error} />
            <Button title="Thử lại" variant="secondary" onPress={() => void vm.retry()} />
          </View>
        ) : (
          <>
            <Card style={styles.status}>
              <View style={styles.statusRow}>
                <Text style={styles.statusTitle}>{data.submitted ? 'Đã gửi lịch rảnh' : 'Chưa gửi lịch rảnh'}</Text>
                <Badge label={data.canEdit ? 'Đang mở' : 'Đã khóa'} tone={data.canEdit ? 'success' : 'warning'} />
              </View>
              <Text style={styles.statusText}>Hạn gửi: {deadlineLabel(data.deadline)}</Text>
              {data.submitted && data.slots.length === 0 && <Text style={styles.statusText}>Bạn đã báo bận cả tuần.</Text>}
            </Card>
            <Notice tone="warning" message={data.lockedReason} />
            {data.shifts.length === 0 && !data.lockedReason && <Notice message="Chi nhánh chưa có ca nào để đăng ký." />}

            {editable && (
              <View style={styles.actions}>
                <Button title="Giống tuần trước" variant="secondary" loading={vm.copying} onPress={() => void vm.copyPreviousWeek()} style={styles.action} />
                <Button
                  title={vm.selected.size === allKeys.length ? 'Bỏ chọn hết' : 'Chọn cả tuần'}
                  variant="secondary"
                  onPress={() => vm.toggle(allKeys, vm.selected.size !== allKeys.length)}
                  style={styles.action}
                />
              </View>
            )}

            {data.shifts.length > 0 &&
              weekDays(data.weekStart).map((day, i) => (
                <DayCard
                  key={day}
                  day={day}
                  label={weekdayLabels[i]}
                  shifts={data.shifts}
                  selected={vm.selected}
                  editable={editable}
                  submitted={data.submitted}
                  onToggle={vm.toggle}
                />
              ))}
          </>
        )}
      </ScrollView>

      {editable && !vm.loading && !vm.error && (
        <View style={styles.footer}>
          <Text style={styles.footerText}>
            Đã chọn {vm.selected.size} ca{vm.dirty ? ' · chưa gửi' : ''}
          </Text>
          <Button
            title={data.submitted ? 'Cập nhật lịch rảnh' : 'Gửi lịch rảnh'}
            loading={vm.saving}
            disabled={data.submitted && !vm.dirty}
            onPress={submit}
            testID="availability-save"
          />
        </View>
      )}
    </SafeAreaView>
  );
}

function WeekButton({ icon, label, disabled, onPress }: { icon: 'chevron-back' | 'chevron-forward'; label: string; disabled: boolean; onPress: () => void }) {
  return (
    <Pressable
      onPress={onPress}
      disabled={disabled}
      style={[styles.navButton, disabled && styles.navDisabled]}
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled }}
      hitSlop={8}
    >
      <Ionicons name={icon} size={20} color={colors.foreground} />
    </Pressable>
  );
}

interface DayCardProps {
  day: string;
  label: string;
  shifts: AvailabilityShift[];
  selected: Set<string>;
  editable: boolean;
  /** Tuần đã gửi lịch rảnh; chưa gửi thì không được coi là bận. */
  submitted: boolean;
  onToggle: (keys: string[], on: boolean) => void;
}

function DayCard({ day, label, shifts, selected, editable, submitted, onToggle }: DayCardProps) {
  const keys = shifts.map((s) => slotKey(day, s.id));
  const count = keys.filter((k) => selected.has(k)).length;
  const all = count === keys.length;

  return (
    <Card style={styles.dayCard}>
      <View style={styles.dayHeader}>
        <Text style={styles.dayName}>{label}</Text>
        <Text style={styles.dayDate}>{formatDayMonth(day)}</Text>
        {editable ? (
          <Pressable onPress={() => onToggle(keys, !all)} accessibilityRole="button" accessibilityLabel={`${all ? 'Bỏ chọn' : 'Chọn'} cả ${label}`} hitSlop={10}>
            <Text style={styles.dayAll}>{all ? 'Bỏ cả ngày' : 'Cả ngày'}</Text>
          </Pressable>
        ) : (
          submitted && count === 0 && <Text style={styles.dayNote}>Không rảnh</Text>
        )}
      </View>
      {shifts.map((s) => {
        const key = slotKey(day, s.id);
        const checked = selected.has(key);
        return (
          <Pressable
            key={s.id}
            onPress={() => onToggle([key], !checked)}
            disabled={!editable}
            style={[styles.shiftRow, checked && styles.shiftChecked, !editable && !checked && styles.shiftOff]}
            accessibilityRole="checkbox"
            accessibilityState={{ checked, disabled: !editable }}
            accessibilityLabel={`${label} ${s.name}`}
          >
            <Ionicons name={checked ? 'checkbox' : 'square-outline'} size={22} color={checked ? colors.primary : colors.borderStrong} />
            <View style={styles.flex}>
              <Text style={styles.shiftName}>{s.name}</Text>
              <Text style={styles.shiftTime}>
                {s.startTime} – {s.endTime}
                {s.isCrossDay ? ' hôm sau' : ''}
              </Text>
            </View>
          </Pressable>
        );
      })}
    </Card>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  center: { flex: 1, backgroundColor: colors.background, alignItems: 'center', justifyContent: 'center', padding: 16 },
  content: { padding: 16, paddingBottom: 24, gap: 10 },
  flex: { flex: 1 },
  errorBox: { alignSelf: 'stretch', gap: 12 },
  loading: { marginTop: 48 },
  weekBar: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: colors.surface,
    borderRadius: radius.lg,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 6,
  },
  navButton: { width: 44, height: 44, borderRadius: radius.md, alignItems: 'center', justifyContent: 'center' },
  navDisabled: { opacity: 0.3 },
  weekInfo: { flex: 1, alignItems: 'center' },
  weekLabel: { fontSize: 15, fontWeight: '700', color: colors.foreground },
  weekRange: { marginTop: 2, fontSize: 13, color: colors.muted },
  status: { gap: 4, paddingVertical: 12 },
  statusRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  statusTitle: { flex: 1, fontSize: 15, fontWeight: '700', color: colors.foreground },
  statusText: { fontSize: 13, color: colors.muted },
  actions: { flexDirection: 'row', gap: 10 },
  action: { flex: 1, paddingHorizontal: 8 },
  dayCard: { paddingVertical: 12, gap: 8 },
  dayHeader: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  dayName: { fontSize: 15, fontWeight: '700', color: colors.foreground },
  dayDate: { flex: 1, fontSize: 14, color: colors.muted },
  dayNote: { fontSize: 13, color: colors.muted },
  dayAll: { fontSize: 13, fontWeight: '700', color: colors.primary },
  shiftRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    minHeight: 52,
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: radius.md,
    borderWidth: 1,
    borderColor: colors.border,
  },
  shiftChecked: { backgroundColor: colors.primarySoft, borderColor: colors.primaryBorder },
  shiftOff: { opacity: 0.55 },
  shiftName: { fontSize: 15, fontWeight: '600', color: colors.foreground },
  shiftTime: { marginTop: 2, fontSize: 13, color: colors.muted },
  footer: { gap: 8, padding: 16, paddingTop: 10, borderTopWidth: 1, borderTopColor: colors.border, backgroundColor: colors.chrome },
  footerText: { textAlign: 'center', fontSize: 13, color: colors.muted },
});
