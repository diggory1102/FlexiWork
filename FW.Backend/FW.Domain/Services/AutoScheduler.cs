using FW.Domain.Entities;

namespace FW.Domain.Services;

/// <summary>Một nhân viên được đưa vào tự phân ca của một tuần.</summary>
/// <param name="Available">Các ô (ngày, ca) đã đăng ký làm được; rỗng = bận cả tuần; null = chưa đăng ký.</param>
/// <param name="LeaveDates">Ngày nghỉ theo đơn đã duyệt.</param>
public record AutoStaffMember(
    int UserId,
    bool IsPartTime,
    int? PrimaryPositionId,
    IReadOnlyCollection<int> SecondaryPositionIds,
    IReadOnlySet<(DateTime Date, int ShiftId)>? Available,
    IReadOnlySet<DateTime> LeaveDates)
{
    public bool IsRegistered => Available is not null;
}

/// <summary>Một ô (ca, ngày) cần người.</summary>
/// <param name="MinStaff">Tối thiểu chung hiệu lực của ô (chưa tính định biên theo vị trí).</param>
public record AutoSlot(Shift Shift, DateTime Date, PositionRequirements Positions, int? MinStaff, int? MaxStaff);

/// <summary>Một ca đã có trong lịch.</summary>
/// <param name="PositionId">Vị trí hiệu lực (vị trí ghi trên ca, không có thì chức vụ chính).</param>
/// <param name="FillsSlot">Ca của chi nhánh đang xếp nên được tính vào định biên; ca nơi khác chỉ dùng để kiểm tra giờ của người đó.</param>
public record AutoExistingShift(int UserId, Shift Shift, DateTime Date, int? PositionId, bool FillsSlot = true);

/// <summary>Một ca được đề xuất.</summary>
/// <param name="FillsPositionId">Vị trí trong định biên mà người này lấp; null = chỗ "ai làm cũng được".</param>
/// <param name="PositionId">Vị trí cần ghi lên ca khi lưu; null = theo chức vụ chính.</param>
/// <param name="IsSecondary">Đứng vị trí kiêm nhiệm.</param>
public record AutoAssignment(int UserId, Shift Shift, DateTime Date, int? FillsPositionId, int? PositionId, bool IsSecondary, bool IsRegistered);

/// <summary>Vì sao một người đảm nhiệm được vị trí lại không được xếp vào ô còn thiếu. Mỗi người chỉ tính một lý do (lý do xét trước).</summary>
public enum AutoBlock
{
    AlreadyInSlot,
    OnLeave,
    PartTimeNotRegistered,
    NotAvailable,
    DailyLimit,
    WeeklyDays,
    WeeklyHours,
    Rest
}

/// <param name="PositionId">Vị trí còn thiếu; null = thiếu người bất kỳ.</param>
/// <param name="Blocked">Số người đảm nhiệm được nhưng không xếp được, theo lý do; rỗng = chi nhánh không có ai đảm nhiệm.</param>
public record AutoShortage(int? PositionId, int Missing, IReadOnlyDictionary<AutoBlock, int> Blocked);

/// <param name="Required">Số người tối thiểu hiệu lực của ô.</param>
/// <param name="Existing">Số người đã có trong lịch.</param>
/// <param name="OverMax">Số chỗ theo định biên không xếp được vì vượt số tối đa của ca (khai báo mâu thuẫn).</param>
public record AutoSlotResult(
    AutoSlot Slot,
    int Required,
    int Existing,
    IReadOnlyList<AutoAssignment> Assigned,
    IReadOnlyList<AutoShortage> Shortages,
    int OverMax);

/// <summary>Kết quả đề xuất: chỉ gồm các ô có yêu cầu về số người, theo ngày rồi giờ bắt đầu.</summary>
public record AutoPlan(IReadOnlyList<AutoSlotResult> Slots)
{
    public IEnumerable<AutoAssignment> Assignments => Slots.SelectMany(s => s.Assigned);
}

/// <summary>
/// Tự phân ca cho một tuần (hàm thuần, kết quả xác định: cùng đầu vào cho cùng đề xuất).
/// <para>
/// Nhu cầu của mỗi ô = số người theo từng vị trí, cộng phần "ai cũng được" nếu tối thiểu chung cao hơn tổng theo vị trí; người đã có
/// trong lịch được trừ trước; không bao giờ vượt số tối đa.
/// </para>
/// <para>
/// Điều kiện của một người: đã đăng ký thì chỉ nhận đúng ô đã đăng ký; chưa đăng ký thì toàn thời gian làm được mọi ngày không nghỉ phép
/// (tối đa <see cref="MaxDaysPerWeekWhenUnregistered"/> ngày một tuần), bán thời gian không được tự phân. Ngoài ra: số ca mỗi ngày,
/// giờ tuần của bán thời gian và giờ nghỉ giữa hai ca theo <see cref="SchedulingSettings"/>.
/// </para>
/// <para>
/// Cách xếp: luôn lấp chỗ có ít người làm được nhất trước (chỗ theo vị trí trước chỗ bất kỳ); chọn người theo thứ tự đúng chức vụ chính →
/// đã đăng ký → đang ít giờ hơn → đảm nhiệm ít vị trí hơn. Còn thiếu thì thử đổi chỗ một bước: chuyển một người đã được đề xuất sang chỗ
/// thiếu nếu có người khác nhận được ca họ bỏ lại.
/// </para>
/// </summary>
public static class AutoScheduler
{
    /// <summary>Số ngày tối đa mỗi tuần của nhân viên toàn thời gian chưa đăng ký (còn ít nhất một ngày nghỉ).</summary>
    public const int MaxDaysPerWeekWhenUnregistered = 6;

    /// <param name="slots">Các ô của MỘT tuần Thứ Hai … Chủ nhật được phép xếp thêm.</param>
    /// <param name="existing">
    /// Lịch hiệu lực của những người liên quan: cả tuần, cộng ngày liền trước và liền sau để kiểm tra giờ nghỉ. Ngoài tuần thì không tính
    /// vào giờ / số ngày của tuần.
    /// </param>
    /// <param name="weekStart">Thứ Hai của tuần.</param>
    public static AutoPlan Plan(DateTime weekStart, IEnumerable<AutoSlot> slots, IEnumerable<AutoStaffMember> staff,
        IEnumerable<AutoExistingShift> existing, SchedulingSettings settings)
    {
        var state = new State(weekStart.Date, staff.OrderBy(s => s.UserId).ToList(), existing.ToList(), settings);
        var demands = slots
            .OrderBy(s => s.Date).ThenBy(s => s.Shift.StartTime).ThenBy(s => s.Shift.Id)
            .Select(state.DemandOf)
            .Where(d => d is not null)
            .Select(d => d!)
            .ToList();

        // Chỗ đòi đúng vị trí được lấp trước toàn bộ chỗ "ai cũng được"
        state.Fill(demands.SelectMany(d => d.Units.Where(u => u.PositionId is not null)).ToList());
        state.Fill(demands.SelectMany(d => d.Units.Where(u => u.PositionId is null)).ToList());
        state.Repair(demands.SelectMany(d => d.Units).ToList());

        return new AutoPlan(demands.Select(state.ResultOf).ToList());
    }

    /// <summary>Một chỗ cần một người.</summary>
    private sealed class Unit
    {
        public Unit(Demand demand, int? positionId)
        {
            Demand = demand;
            PositionId = positionId;
        }

        public Demand Demand { get; }
        public int? PositionId { get; }
        public AutoStaffMember? Taken { get; set; }
        public AutoSlot Slot => Demand.Slot;
    }

    private sealed class Demand
    {
        public Demand(AutoSlot slot, int required, int existing, int overMax)
        {
            Slot = slot;
            Required = required;
            Existing = existing;
            OverMax = overMax;
        }

        public AutoSlot Slot { get; }
        public int Required { get; }
        public int Existing { get; }
        public int OverMax { get; }
        public List<Unit> Units { get; } = new();
    }

    private sealed class State
    {
        private readonly DateTime _weekStart;
        private readonly IReadOnlyList<AutoStaffMember> _staff;
        private readonly IReadOnlyList<AutoExistingShift> _existing;
        private readonly SchedulingSettings _settings;

        /// <summary>Mọi ca của từng người: đã có trong lịch và vừa đề xuất.</summary>
        private readonly Dictionary<int, List<(Shift Shift, DateTime Date)>> _busy;

        public State(DateTime weekStart, IReadOnlyList<AutoStaffMember> staff, IReadOnlyList<AutoExistingShift> existing,
            SchedulingSettings settings)
        {
            _weekStart = weekStart;
            _staff = staff;
            _existing = existing;
            _settings = settings;
            _busy = existing.GroupBy(e => e.UserId)
                .ToDictionary(g => g.Key, g => g.Select(e => (e.Shift, e.Date.Date)).ToList());
        }

        /// <returns>Null nếu ô không yêu cầu người nào.</returns>
        public Demand? DemandOf(AutoSlot slot)
        {
            var required = PositionStaffing.EffectiveMin(slot.MinStaff, slot.Positions) ?? 0;
            if (required == 0) return null;

            var present = _existing
                .Where(e => e.FillsSlot && e.Shift.Id == slot.Shift.Id && e.Date.Date == slot.Date.Date)
                .ToList();

            // Người đã có lấp chỗ đúng vị trí của họ trước, phần dư tính vào chỗ "ai cũng được"
            var open = new List<int?>();
            foreach (var need in slot.Positions.Positions)
            {
                var filled = present.Count(e => e.PositionId == need.PositionId);
                for (var i = filled; i < need.Headcount; i++) open.Add(need.PositionId);
            }
            var any = required - present.Count - open.Count;
            for (var i = 0; i < any; i++) open.Add(null);

            var overMax = 0;
            if (slot.MaxStaff is { } max)
            {
                var room = Math.Max(0, max - present.Count);
                if (open.Count > room)
                {
                    overMax = open.Count - room;
                    open.RemoveRange(room, overMax);
                }
            }

            var demand = new Demand(slot, required, present.Count, overMax);
            demand.Units.AddRange(open.Select(position => new Unit(demand, position)));
            return demand;
        }

        public void Fill(IReadOnlyList<Unit> units)
        {
            var open = units.ToList();
            while (open.Count > 0)
            {
                // Chỗ khó nhất (ít người làm được nhất) trước; bằng nhau thì theo thứ tự ngày, giờ
                var next = open
                    .Select((unit, order) => (Unit: unit, Order: order, Candidates: Candidates(unit)))
                    .OrderBy(x => x.Candidates.Count == 0 ? int.MaxValue : x.Candidates.Count)
                    .ThenBy(x => x.Order)
                    .First();
                if (next.Candidates.Count == 0) return;

                Assign(next.Unit, next.Candidates[0]);
                open.Remove(next.Unit);
            }
        }

        /// <summary>Đổi chỗ một bước. Mỗi lần thành công lấp thêm đúng một chỗ nên vòng lặp luôn dừng.</summary>
        public void Repair(IReadOnlyList<Unit> units)
        {
            while (units.Where(u => u.Taken is null).Any(open => TryFill(open) || TrySwapInto(open, units)))
            {
            }
        }

        private bool TryFill(Unit open)
        {
            var candidates = Candidates(open);
            if (candidates.Count == 0) return false;
            Assign(open, candidates[0]);
            return true;
        }

        private bool TrySwapInto(Unit open, IReadOnlyList<Unit> units)
        {
            foreach (var mover in _staff.Where(s => IsQualified(s, open.PositionId)))
            {
                foreach (var from in units.Where(u => u.Taken?.UserId == mover.UserId).ToList())
                {
                    Release(from);
                    if (BlockOf(mover, open.Slot) is null)
                    {
                        Assign(open, mover);
                        var replacement = Candidates(from).FirstOrDefault(c => c.UserId != mover.UserId);
                        if (replacement is not null)
                        {
                            Assign(from, replacement);
                            return true;
                        }
                        Release(open);
                    }
                    Assign(from, mover);
                }
            }
            return false;
        }

        public AutoSlotResult ResultOf(Demand demand)
        {
            var assigned = demand.Units.Where(u => u.Taken is not null).Select(ToAssignment).ToList();
            var shortages = demand.Units.Where(u => u.Taken is null)
                .GroupBy(u => u.PositionId)
                .Select(g => new AutoShortage(g.Key, g.Count(), Reasons(g.First())))
                .ToList();
            return new AutoSlotResult(demand.Slot, demand.Required, demand.Existing, assigned, shortages, demand.OverMax);
        }

        private IReadOnlyDictionary<AutoBlock, int> Reasons(Unit unit) => _staff
            .Where(s => IsQualified(s, unit.PositionId))
            .Select(s => BlockOf(s, unit.Slot))
            .Where(b => b is not null)
            .GroupBy(b => b!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        private static AutoAssignment ToAssignment(Unit unit)
        {
            var person = unit.Taken!;
            var secondary = unit.PositionId is { } position && person.PrimaryPositionId != position;
            return new AutoAssignment(person.UserId, unit.Slot.Shift, unit.Slot.Date.Date, unit.PositionId,
                secondary ? unit.PositionId : null, secondary, person.IsRegistered);
        }

        private IReadOnlyList<AutoStaffMember> Candidates(Unit unit) => _staff
            .Where(s => IsQualified(s, unit.PositionId) && BlockOf(s, unit.Slot) is null)
            .OrderBy(s => unit.PositionId is not null && s.PrimaryPositionId != unit.PositionId ? 1 : 0)
            .ThenBy(s => s.IsRegistered ? 0 : 1)
            .ThenBy(s => WeekMinutes(s.UserId))
            .ThenBy(s => s.SecondaryPositionIds.Count)
            .ThenBy(s => s.UserId)
            .ToList();

        private static bool IsQualified(AutoStaffMember person, int? positionId) =>
            positionId is not { } position || PositionStaffing.IsQualified(person.PrimaryPositionId, person.SecondaryPositionIds, position);

        /// <returns>Lý do đầu tiên khiến người này không nhận được ô; null = nhận được.</returns>
        private AutoBlock? BlockOf(AutoStaffMember person, AutoSlot slot)
        {
            var date = slot.Date.Date;
            var mine = _busy.GetValueOrDefault(person.UserId) ?? new List<(Shift Shift, DateTime Date)>();

            if (mine.Any(x => x.Shift.Id == slot.Shift.Id && x.Date == date)) return AutoBlock.AlreadyInSlot;
            if (person.LeaveDates.Contains(date)) return AutoBlock.OnLeave;
            if (person.Available is { } available)
            {
                if (!available.Contains((date, slot.Shift.Id))) return AutoBlock.NotAvailable;
            }
            else if (person.IsPartTime)
            {
                return AutoBlock.PartTimeNotRegistered;
            }

            if (mine.Count(x => x.Date == date) >= _settings.MaxShiftsPerDay) return AutoBlock.DailyLimit;

            if (!person.IsRegistered)
            {
                var days = mine.Where(x => InWeek(x.Date)).Select(x => x.Date).Distinct().ToList();
                if (!days.Contains(date) && days.Count >= MaxDaysPerWeekWhenUnregistered) return AutoBlock.WeeklyDays;
            }

            if (person.IsPartTime && WeekMinutes(person.UserId) + slot.Shift.WorkingMinutes > _settings.PartTimeMaxWeeklyHours * 60)
            {
                return AutoBlock.WeeklyHours;
            }

            var rest = TimeSpan.FromHours(_settings.MinRestHours);
            var start = slot.Shift.StartAt(date);
            var end = slot.Shift.EndAt(date);
            // Đạt khi ca này kết thúc đủ sớm trước ca kia, hoặc bắt đầu đủ muộn sau ca kia (chồng giờ thì không đạt cả hai)
            var tooClose = mine.Any(x => !(end + rest <= x.Shift.StartAt(x.Date) || x.Shift.EndAt(x.Date) + rest <= start));
            return tooClose ? AutoBlock.Rest : null;
        }

        private bool InWeek(DateTime date) => date >= _weekStart && date < _weekStart.AddDays(7);

        private int WeekMinutes(int userId) =>
            _busy.TryGetValue(userId, out var list) ? list.Where(x => InWeek(x.Date)).Sum(x => x.Shift.WorkingMinutes) : 0;

        private void Assign(Unit unit, AutoStaffMember person)
        {
            unit.Taken = person;
            if (!_busy.TryGetValue(person.UserId, out var list)) _busy[person.UserId] = list = new List<(Shift Shift, DateTime Date)>();
            list.Add((unit.Slot.Shift, unit.Slot.Date.Date));
        }

        private void Release(Unit unit)
        {
            var list = _busy[unit.Taken!.UserId];
            list.RemoveAt(list.FindIndex(x => x.Shift.Id == unit.Slot.Shift.Id && x.Date == unit.Slot.Date.Date));
            unit.Taken = null;
        }
    }
}
