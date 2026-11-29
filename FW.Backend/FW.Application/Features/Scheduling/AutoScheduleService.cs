using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Common.Security;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Domain.Services;

namespace FW.Application.Features.Scheduling;

public class AutoSchedulePreviewRequest
{
    /// <summary>Bỏ trống = chi nhánh của Quản lý đang đăng nhập; Admin/HR bắt buộc chọn.</summary>
    public int? BranchId { get; set; }

    /// <summary>Thứ Hai của tuần cần phân ca.</summary>
    public DateOnly WeekStart { get; set; }
}

/// <summary>Một ca được đề xuất. Bốn trường đầu trùng với một dòng của <see cref="CreateSchedulesRequest"/> để lưu lại.</summary>
/// <param name="PositionId">Vị trí cần ghi lên ca; null = theo chức vụ chính.</param>
/// <param name="FillsPositionId">Vị trí trong định biên được lấp; null = chỗ "ai làm cũng được".</param>
public record AutoScheduleAssignmentDto(
    int UserId, int ShiftId, DateOnly WorkDate, int? PositionId,
    string EmployeeCode, string FullName, string EmploymentType,
    int? FillsPositionId, string? FillsPositionTitle, bool IsSecondary, bool Registered);

/// <param name="PositionId">Vị trí còn thiếu; null = thiếu người bất kỳ.</param>
public record AutoScheduleShortageDto(int? PositionId, string? PositionTitle, int Missing, IReadOnlyList<string> Reasons);

public record AutoScheduleSlotDto(
    DateOnly WorkDate, int ShiftId, string ShiftCode, string ShiftName, string StartTime, string EndTime,
    int Required, int Existing, int Proposed, IReadOnlyList<AutoScheduleShortageDto> Shortages);

/// <param name="ExistingShifts">Số ca đã có trong tuần.</param>
/// <param name="TotalHours">Tổng giờ làm trong tuần nếu lưu đề xuất.</param>
public record AutoScheduleEmployeeDto(
    int UserId, string EmployeeCode, string FullName, string EmploymentType, bool Registered,
    int ExistingShifts, int ProposedShifts, decimal TotalHours);

/// <param name="IsClosed">Đã qua hạn đăng ký lịch rảnh; chưa qua thì đề xuất còn có thể thay đổi.</param>
/// <param name="MissingCount">Số chỗ còn thiếu sau khi cộng đề xuất.</param>
public record AutoSchedulePreviewDto(
    int BranchId, DateOnly WeekStart, DateOnly WeekEnd, DateTime Deadline, bool IsClosed,
    int RequiredCount, int ProposedCount, int MissingCount,
    IReadOnlyList<AutoScheduleAssignmentDto> Assignments,
    IReadOnlyList<AutoScheduleSlotDto> Slots,
    IReadOnlyList<AutoScheduleEmployeeDto> Employees,
    IReadOnlyList<string> Warnings);

public interface IAutoScheduleService
{
    /// <summary>Đề xuất phân ca cho một tuần. Chỉ đọc: không ghi lịch nào.</summary>
    Task<AutoSchedulePreviewDto> PreviewAsync(AutoSchedulePreviewRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Tự phân ca (bản xem trước): gom định biên, lịch rảnh, đơn nghỉ và lịch đã có của một tuần rồi chạy <see cref="AutoScheduler"/>.
/// Chỉ xếp thêm vào các ca chưa bắt đầu. Muốn lưu thì gửi các dòng đề xuất qua <see cref="IScheduleService.CreateAsync"/>,
/// nơi kiểm tra lại toàn bộ quy tắc xếp lịch.
/// </summary>
public class AutoScheduleService : IAutoScheduleService
{
    private const int MaxNamesInWarning = 15;

    private readonly IScheduleRepository _schedules;
    private readonly IShiftRepository _shifts;
    private readonly IShiftStaffingRuleRepository _staffingRules;
    private readonly IShiftPositionRequirementRepository _requirements;
    private readonly IBranchRepository _branches;
    private readonly IPositionRepository _positions;
    private readonly IUserRepository _users;
    private readonly IUserSecondaryPositionRepository _secondaryPositions;
    private readonly IAvailabilityRepository _availability;
    private readonly ILeaveRequestRepository _leaveRequests;
    private readonly ISchedulingSettingsService _settings;
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeProvider _clock;

    public AutoScheduleService(
        IScheduleRepository schedules,
        IShiftRepository shifts,
        IShiftStaffingRuleRepository staffingRules,
        IShiftPositionRequirementRepository requirements,
        IBranchRepository branches,
        IPositionRepository positions,
        IUserRepository users,
        IUserSecondaryPositionRepository secondaryPositions,
        IAvailabilityRepository availability,
        ILeaveRequestRepository leaveRequests,
        ISchedulingSettingsService settings,
        ICurrentUserService currentUser,
        IDateTimeProvider clock)
    {
        _schedules = schedules;
        _shifts = shifts;
        _staffingRules = staffingRules;
        _requirements = requirements;
        _branches = branches;
        _positions = positions;
        _users = users;
        _secondaryPositions = secondaryPositions;
        _availability = availability;
        _leaveRequests = leaveRequests;
        _settings = settings;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<AutoSchedulePreviewDto> PreviewAsync(AutoSchedulePreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var branchId = request.BranchId ?? _currentUser.GetBranchScope() ?? throw new BadRequestException("Vui lòng chọn chi nhánh.");
        _currentUser.EnsureCanAccessBranch(branchId);
        var branch = await _branches.GetByIdAsync(branchId, cancellationToken) ?? throw new NotFoundException("Chi nhánh", branchId);
        if (branch.Status != BranchStatus.Active) throw new BadRequestException("Chi nhánh đã ngừng hoạt động, không thể xếp lịch.");

        var weekStart = request.WeekStart;
        if (weekStart == default) throw new BadRequestException("Vui lòng chọn tuần cần phân ca.");
        var from = ToDateTime(weekStart);
        if (!AvailabilityRules.IsWeekStart(from)) throw new BadRequestException("Tuần phải bắt đầu từ Thứ Hai.");
        var weekEnd = weekStart.AddDays(6);
        var to = ToDateTime(weekEnd);
        if (weekEnd < _clock.Today) throw new BadRequestException("Không phân ca cho tuần đã qua.");
        if (weekStart.DayNumber - _clock.Today.DayNumber > ScheduleService.MaxAdvanceDays)
        {
            throw new BadRequestException($"Chỉ xếp lịch trước tối đa {ScheduleService.MaxAdvanceDays} ngày.");
        }

        var settings = await _settings.GetAsync(cancellationToken);

        var ids = await _users.GetIdsByBranchAsync(branchId, cancellationToken);
        var staff = (await _users.GetByIdsAsync(ids, cancellationToken))
            .Where(u => u.IsActive)
            .OrderBy(u => u.FullName).ThenBy(u => u.EmployeeCode)
            .ToList();
        var staffIds = staff.Select(u => u.Id).ToList();

        var shifts = await _shifts.GetAvailableForBranchAsync(branchId, cancellationToken);
        var slots = await BuildSlotsAsync(branchId, shifts, from, to, cancellationToken);

        // Lịch của chi nhánh trong tuần (tính vào định biên) và lịch của nhân viên quanh tuần (kiểm tra giờ nghỉ)
        var branchRows = (await _schedules.GetDetailsAsync(
                new ScheduleQuery { BranchId = branchId, FromDate = from, ToDate = to }, cancellationToken))
            .Where(s => IsActive(s.Status))
            .ToList();
        var ownRows = (await _schedules.GetActiveByUsersAsync(staffIds, from.AddDays(-1), to.AddDays(1), cancellationToken))
            .Where(s => IsActive(s.Status))
            .ToList();
        var shiftById = (await _shifts.GetByIdsAsync(
                branchRows.Select(r => r.ShiftId).Concat(ownRows.Select(r => r.ShiftId)).Distinct(), includeDeleted: true, cancellationToken))
            .ToDictionary(s => s.Id);

        var primary = staff.ToDictionary(u => u.Id, u => u.PositionId);
        var counted = branchRows.Select(r => r.Id).ToHashSet();
        var existing = branchRows
            .Where(r => shiftById.ContainsKey(r.ShiftId))
            .Select(r => new AutoExistingShift(r.UserId, shiftById[r.ShiftId], r.WorkDate.Date, r.PositionId))
            .Concat(ownRows
                .Where(r => !counted.Contains(r.Id) && shiftById.ContainsKey(r.ShiftId))
                .Select(r => new AutoExistingShift(r.UserId, shiftById[r.ShiftId], r.WorkDate.Date,
                    r.PositionId ?? primary.GetValueOrDefault(r.UserId), FillsSlot: false)))
            .ToList();

        var secondary = await _secondaryPositions.GetByUserIdsAsync(staffIds, cancellationToken);
        var weeks = (await _availability.GetWeeksAsync(staffIds, from, cancellationToken)).ToDictionary(w => w.UserId);
        var chosen = (await _availability.GetSlotsAsync(weeks.Values.Select(w => w.Id), cancellationToken)).ToLookup(s => s.WeekId);
        var leaves = await _leaveRequests.GetApprovedLeavesAsync(staffIds, from, to, cancellationToken);

        var members = staff.Select(u => new AutoStaffMember(
            u.Id,
            u.EmploymentType == EmploymentType.PartTime,
            u.PositionId,
            (secondary.GetValueOrDefault(u.Id) ?? Array.Empty<int>()).ToList(),
            weeks.TryGetValue(u.Id, out var week)
                ? chosen[week.Id].Select(s => (s.WorkDate.Date, s.ShiftId)).ToHashSet()
                : null,
            Enumerable.Range(0, 7).Select(i => from.AddDays(i))
                .Where(day => leaves.Any(l => l.UserId == u.Id && l.Covers(day)))
                .ToHashSet())).ToList();

        var plan = AutoScheduler.Plan(from, slots, members, existing, settings);

        var titles = (await _positions.GetAllAsync(cancellationToken)).ToDictionary(p => p.Id, p => p.Title);
        var people = staff.ToDictionary(u => u.Id);
        var assignments = plan.Assignments
            .OrderBy(a => a.Date).ThenBy(a => a.Shift.StartTime).ThenBy(a => a.Shift.Id).ThenBy(a => people[a.UserId].FullName)
            .Select(a => ToDto(a, people[a.UserId], titles))
            .ToList();
        var slotDtos = plan.Slots.Select(s => ToDto(s, titles)).ToList();

        var employees = members.Select(m =>
        {
            var user = people[m.UserId];
            var had = existing.Where(e => e.UserId == m.UserId && e.Date >= from && e.Date <= to).ToList();
            var added = plan.Assignments.Where(a => a.UserId == m.UserId).ToList();
            var minutes = had.Sum(e => e.Shift.WorkingMinutes) + added.Sum(a => a.Shift.WorkingMinutes);
            return new AutoScheduleEmployeeDto(user.Id, user.EmployeeCode, user.FullName, user.EmploymentType, m.IsRegistered,
                had.Count, added.Count, Math.Round(minutes / 60m, 2));
        }).ToList();

        var deadline = AvailabilityRules.Deadline(from, settings);
        var closed = _clock.Now >= deadline;
        var missing = slotDtos.Sum(s => s.Shortages.Sum(x => x.Missing));

        return new AutoSchedulePreviewDto(branchId, weekStart, weekEnd, deadline, closed,
            slotDtos.Sum(s => s.Required), assignments.Count, missing,
            assignments, slotDtos, employees,
            Warnings(plan, members, people, slots.Count, closed, deadline));
    }

    /// <summary>Các ô chưa bắt đầu của tuần, kèm định biên hiệu lực. Ô không yêu cầu người sẽ được thuật toán bỏ qua.</summary>
    private async Task<IReadOnlyList<AutoSlot>> BuildSlotsAsync(int branchId, IReadOnlyList<Shift> shifts, DateTime from, DateTime to,
        CancellationToken cancellationToken)
    {
        var rules = (await _staffingRules.GetForRangeAsync(branchId, from, to, cancellationToken)).ToLookup(r => r.ShiftId);
        var rows = (await _requirements.GetForRangeAsync(branchId, from, to, cancellationToken)).ToLookup(r => r.ShiftId);

        var slots = new List<AutoSlot>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            foreach (var shift in shifts)
            {
                if (shift.StartAt(day) <= _clock.Now) continue;
                var limits = ShiftStaffing.Resolve(shift, rules[shift.Id], day);
                var positions = PositionStaffing.Resolve(rows[shift.Id], day);
                if ((PositionStaffing.EffectiveMin(limits.Min, positions) ?? 0) == 0) continue;
                slots.Add(new AutoSlot(shift, day, positions, limits.Min, limits.Max));
            }
        }
        return slots;
    }

    private static IReadOnlyList<string> Warnings(AutoPlan plan, IReadOnlyList<AutoStaffMember> members,
        IReadOnlyDictionary<int, User> people, int slotCount, bool closed, DateTime deadline)
    {
        var warnings = new List<string>();
        if (slotCount == 0)
        {
            warnings.Add("Không có ca nào cần người: chưa khai báo số người tối thiểu hoặc định biên theo vị trí, " +
                         "hoặc mọi ca của tuần đã bắt đầu.");
        }
        if (!closed)
        {
            warnings.Add($"Chưa hết hạn đăng ký lịch rảnh (hạn {deadline:HH:mm dd/MM}); đề xuất có thể thay đổi.");
        }

        var silent = members.Where(m => !m.IsRegistered).ToList();
        var partTime = silent.Where(m => m.IsPartTime).Select(m => people[m.UserId].FullName).ToList();
        if (partTime.Count > 0)
        {
            warnings.Add($"{partTime.Count} nhân viên bán thời gian chưa đăng ký nên không được tự phân: {Names(partTime)}.");
        }
        var fullTime = silent.Where(m => !m.IsPartTime).Select(m => people[m.UserId].FullName).ToList();
        if (fullTime.Count > 0)
        {
            warnings.Add($"{fullTime.Count} nhân viên toàn thời gian chưa đăng ký, được coi là làm được mọi ngày không nghỉ phép " +
                         $"(tối đa {AutoScheduler.MaxDaysPerWeekWhenUnregistered} ngày): {Names(fullTime)}.");
        }

        foreach (var slot in plan.Slots.Where(s => s.OverMax > 0))
        {
            warnings.Add($"{slot.Slot.Date:dd/MM} ca {slot.Slot.Shift.ShiftCode}: định biên cần nhiều hơn số tối đa " +
                         $"{slot.Slot.MaxStaff} người ({slot.OverMax} chỗ không xếp).");
        }
        return warnings;
    }

    /// <summary>Chi nhánh đông người: chỉ nêu vài tên đầu, còn lại đếm.</summary>
    private static string Names(IReadOnlyList<string> names) => names.Count <= MaxNamesInWarning
        ? string.Join(", ", names)
        : $"{string.Join(", ", names.Take(MaxNamesInWarning))} và {names.Count - MaxNamesInWarning} người khác";

    private static AutoScheduleAssignmentDto ToDto(AutoAssignment a, User user, IReadOnlyDictionary<int, string> titles) => new(
        a.UserId, a.Shift.Id, DateOnly.FromDateTime(a.Date), a.PositionId,
        user.EmployeeCode, user.FullName, user.EmploymentType,
        a.FillsPositionId, Title(titles, a.FillsPositionId), a.IsSecondary, a.IsRegistered);

    private static AutoScheduleSlotDto ToDto(AutoSlotResult s, IReadOnlyDictionary<int, string> titles) => new(
        DateOnly.FromDateTime(s.Slot.Date), s.Slot.Shift.Id, s.Slot.Shift.ShiftCode, s.Slot.Shift.Name,
        ShiftTime.Format(s.Slot.Shift.StartTime), ShiftTime.Format(s.Slot.Shift.EndTime),
        s.Required, s.Existing, s.Assigned.Count,
        s.Shortages.Select(x => new AutoScheduleShortageDto(x.PositionId, Title(titles, x.PositionId), x.Missing, Describe(x))).ToList());

    private static IReadOnlyList<string> Describe(AutoShortage shortage)
    {
        if (shortage.Blocked.Count == 0)
        {
            return new[] { shortage.PositionId is null
                ? "Chi nhánh không còn ai để xếp."
                : "Chi nhánh không có ai đảm nhiệm vị trí này." };
        }
        return shortage.Blocked.OrderBy(x => x.Key).Select(x => $"{x.Value} người {Reason(x.Key)}").ToList();
    }

    private static string Reason(AutoBlock block) => block switch
    {
        AutoBlock.AlreadyInSlot => "đã ở trong ca này",
        AutoBlock.OnLeave => "nghỉ phép",
        AutoBlock.PartTimeNotRegistered => "bán thời gian chưa đăng ký",
        AutoBlock.NotAvailable => "không đăng ký rảnh ca này",
        AutoBlock.DailyLimit => "đã đủ số ca trong ngày",
        AutoBlock.WeeklyDays => "đã đủ số ngày làm trong tuần",
        AutoBlock.WeeklyHours => "sẽ vượt giờ làm tối đa trong tuần",
        AutoBlock.Rest => "không đủ giờ nghỉ giữa hai ca",
        _ => "không xếp được"
    };

    private static string? Title(IReadOnlyDictionary<int, string> titles, int? positionId) =>
        positionId is { } id ? titles.GetValueOrDefault(id) : null;

    private static bool IsActive(string status) => status != ScheduleStatus.Cancelled && status != ScheduleStatus.OnLeave;

    private static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);
}
