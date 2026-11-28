using System.ComponentModel.DataAnnotations;
using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Common.Security;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Domain.Services;

namespace FW.Application.Features.Scheduling;

/// <summary>Một ô (ngày, ca) làm được.</summary>
public record AvailabilitySlotDto(DateOnly Date, int ShiftId);

/// <summary>Ca của chi nhánh để chọn khi đăng ký lịch rảnh.</summary>
public record AvailabilityShiftDto(int Id, string ShiftCode, string Name, string StartTime, string EndTime, bool IsCrossDay);

/// <param name="Deadline">Thời điểm khóa đăng ký của tuần này.</param>
/// <param name="CanEdit">Còn sửa được không; không thì <paramref name="LockedReason"/> nêu lý do.</param>
/// <param name="Submitted">Đã nộp chưa — nộp mà <paramref name="Slots"/> rỗng nghĩa là bận cả tuần.</param>
public record MyAvailabilityDto(
    DateOnly WeekStart,
    DateOnly WeekEnd,
    DateTime Deadline,
    bool CanEdit,
    string? LockedReason,
    bool Submitted,
    DateTime? SubmittedAt,
    IReadOnlyList<AvailabilityShiftDto> Shifts,
    IReadOnlyList<AvailabilitySlotDto> Slots);

public record EmployeeAvailabilityDto(
    int UserId,
    string EmployeeCode,
    string FullName,
    string EmploymentType,
    bool Submitted,
    DateTime? SubmittedAt,
    IReadOnlyList<AvailabilitySlotDto> Slots);

/// <param name="IsClosed">Đã qua hạn đăng ký (quản lý có thể bắt đầu xếp lịch).</param>
public record BranchAvailabilityDto(
    int BranchId,
    DateOnly WeekStart,
    DateOnly WeekEnd,
    DateTime Deadline,
    bool IsClosed,
    int SubmittedCount,
    IReadOnlyList<EmployeeAvailabilityDto> Employees);

public class AvailabilitySlotRequest
{
    public DateOnly Date { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Thiếu ca làm việc.")]
    public int ShiftId { get; set; }
}

public class SaveAvailabilityRequest
{
    /// <summary>Thứ Hai của tuần đăng ký.</summary>
    public DateOnly WeekStart { get; set; }

    /// <summary>Toàn bộ ô làm được của tuần (thay bản cũ); để rỗng = bận cả tuần.</summary>
    [Required(ErrorMessage = "Thiếu danh sách ca làm được.")]
    [MaxLength(AvailabilityService.MaxSlots, ErrorMessage = "Danh sách ca quá dài.")]
    public List<AvailabilitySlotRequest> Slots { get; set; } = new();
}

public interface IAvailabilityService
{
    /// <summary>Lịch rảnh của người đang đăng nhập; bỏ trống tuần = tuần sớm nhất còn đăng ký được.</summary>
    Task<MyAvailabilityDto> GetMineAsync(DateOnly? weekStart, CancellationToken cancellationToken = default);

    /// <summary>Nộp / sửa lịch rảnh của mình cho một tuần còn hạn.</summary>
    Task<MyAvailabilityDto> SaveMineAsync(SaveAvailabilityRequest request, CancellationToken cancellationToken = default);

    /// <summary>Lịch rảnh của mọi nhân sự đang làm việc ở chi nhánh, gồm cả người chưa đăng ký.</summary>
    Task<BranchAvailabilityDto> GetBranchAsync(int? branchId, DateOnly? weekStart, CancellationToken cancellationToken = default);
}

/// <summary>
/// Đăng ký lịch rảnh theo tuần (đầu vào của tự phân ca). Nhân viên chỉ sửa lịch của chính mình và chỉ trước hạn
/// (<see cref="AvailabilityRules"/>); Quản lý xem của chi nhánh mình, Admin/HR xem mọi chi nhánh. Không ai đăng ký hộ:
/// người chưa đăng ký mà đồng ý đi làm thì Quản lý xếp tay.
/// </summary>
public class AvailabilityService : IAvailabilityService
{
    public const int MaxSlots = 500;

    private readonly IAvailabilityRepository _availability;
    private readonly IShiftRepository _shifts;
    private readonly IUserRepository _users;
    private readonly ISchedulingSettingsService _settings;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeProvider _clock;

    public AvailabilityService(
        IAvailabilityRepository availability,
        IShiftRepository shifts,
        IUserRepository users,
        ISchedulingSettingsService settings,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IDateTimeProvider clock)
    {
        _availability = availability;
        _shifts = shifts;
        _users = users;
        _settings = settings;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<MyAvailabilityDto> GetMineAsync(DateOnly? weekStart, CancellationToken cancellationToken = default)
    {
        var me = await GetMeAsync(cancellationToken);
        var settings = await _settings.GetAsync(cancellationToken);
        var week = ResolveWeek(weekStart, settings);
        return await BuildMineAsync(me, week, settings, cancellationToken);
    }

    public async Task<MyAvailabilityDto> SaveMineAsync(SaveAvailabilityRequest request, CancellationToken cancellationToken = default)
    {
        var me = await GetMeAsync(cancellationToken);
        var branchId = me.BranchId ?? throw new BadRequestException("Bạn chưa thuộc chi nhánh nào nên chưa đăng ký được lịch rảnh.");
        var settings = await _settings.GetAsync(cancellationToken);
        if (request.WeekStart == default) throw new BadRequestException("Vui lòng chọn tuần đăng ký.");

        var week = ToDateTime(request.WeekStart);
        var locked = AvailabilityRules.ValidateEditable(week, _clock.Now, settings);
        if (locked != null) throw new BadRequestException(locked);
        if (request.Slots.Count > MaxSlots) throw new BadRequestException("Danh sách ca quá dài.");

        var shifts = (await _shifts.GetAvailableForBranchAsync(branchId, cancellationToken)).Select(s => s.Id).ToHashSet();
        var weekEnd = request.WeekStart.AddDays(6);
        var slots = new List<(DateTime WorkDate, int ShiftId)>();
        foreach (var slot in request.Slots)
        {
            if (slot.Date < request.WeekStart || slot.Date > weekEnd)
            {
                throw new BadRequestException($"Ngày {slot.Date:dd/MM/yyyy} không thuộc tuần đang đăng ký.");
            }
            if (!shifts.Contains(slot.ShiftId))
            {
                throw new BadRequestException($"Ca #{slot.ShiftId} không tồn tại hoặc không áp dụng cho chi nhánh của bạn.");
            }
            slots.Add((ToDateTime(slot.Date), slot.ShiftId));
        }

        var distinct = slots.Distinct().ToList();
        await _unitOfWork.ExecuteInTransactionAsync(
            ct => _availability.SaveAsync(me.Id, week, _clock.Now, distinct, ct), cancellationToken);

        return await BuildMineAsync(me, week, settings, cancellationToken);
    }

    public async Task<BranchAvailabilityDto> GetBranchAsync(int? branchId, DateOnly? weekStart, CancellationToken cancellationToken = default)
    {
        var branch = branchId ?? _currentUser.GetBranchScope() ?? throw new BadRequestException("Vui lòng chọn chi nhánh.");
        _currentUser.EnsureCanAccessBranch(branch);

        var settings = await _settings.GetAsync(cancellationToken);
        var week = ResolveWeek(weekStart, settings);

        var ids = await _users.GetIdsByBranchAsync(branch, cancellationToken);
        var staff = (await _users.GetByIdsAsync(ids, cancellationToken))
            .Where(u => u.Status == UserStatus.Active)
            .OrderBy(u => u.FullName).ThenBy(u => u.EmployeeCode)
            .ToList();
        var weeks = (await _availability.GetWeeksAsync(staff.Select(u => u.Id), week, cancellationToken)).ToDictionary(w => w.UserId);
        var slots = (await _availability.GetSlotsAsync(weeks.Values.Select(w => w.Id), cancellationToken)).ToLookup(s => s.WeekId);
        // Ca đã xóa, hoặc ca của chi nhánh cũ (nhân viên vừa chuyển chi nhánh), không còn ý nghĩa
        var shifts = (await _shifts.GetAvailableForBranchAsync(branch, cancellationToken)).Select(s => s.Id).ToHashSet();

        var employees = staff.Select(u =>
        {
            var submitted = weeks.GetValueOrDefault(u.Id);
            IReadOnlyList<AvailabilitySlotDto> mine = submitted is null
                ? Array.Empty<AvailabilitySlotDto>()
                : ToDtos(slots[submitted.Id], shifts);
            return new EmployeeAvailabilityDto(u.Id, u.EmployeeCode, u.FullName, u.EmploymentType,
                submitted is not null, submitted?.SubmittedAt, mine);
        }).ToList();

        var deadline = AvailabilityRules.Deadline(week, settings);
        var start = DateOnly.FromDateTime(week);
        return new BranchAvailabilityDto(branch, start, start.AddDays(6), deadline, _clock.Now >= deadline,
            employees.Count(e => e.Submitted), employees);
    }

    // ------------------------------------------------------------------

    private async Task<User> GetMeAsync(CancellationToken cancellationToken)
    {
        var id = _currentUser.UserId ?? throw new UnauthorizedException();
        return await _users.GetByIdAsync(id, cancellationToken) ?? throw new UnauthorizedException();
    }

    private DateTime ResolveWeek(DateOnly? weekStart, SchedulingSettings settings)
    {
        if (weekStart is not { } requested || requested == default) return AvailabilityRules.NextOpenWeek(_clock.Now, settings);
        var week = ToDateTime(requested);
        if (!AvailabilityRules.IsWeekStart(week)) throw new BadRequestException("Tuần phải bắt đầu từ Thứ Hai.");
        return week;
    }

    private async Task<MyAvailabilityDto> BuildMineAsync(User me, DateTime week, SchedulingSettings settings,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Shift> shifts = me.BranchId is { } branchId
            ? await _shifts.GetAvailableForBranchAsync(branchId, cancellationToken)
            : Array.Empty<Shift>();
        var submitted = (await _availability.GetWeeksAsync(new[] { me.Id }, week, cancellationToken)).FirstOrDefault();
        IReadOnlyList<AvailabilitySlotDto> slots = submitted is null
            ? Array.Empty<AvailabilitySlotDto>()
            : ToDtos(await _availability.GetSlotsAsync(new[] { submitted.Id }, cancellationToken), shifts.Select(s => s.Id).ToHashSet());

        var locked = me.BranchId is null
            ? "Bạn chưa thuộc chi nhánh nào nên chưa đăng ký được lịch rảnh."
            : AvailabilityRules.ValidateEditable(week, _clock.Now, settings);
        var start = DateOnly.FromDateTime(week);
        return new MyAvailabilityDto(start, start.AddDays(6), AvailabilityRules.Deadline(week, settings), locked is null, locked,
            submitted is not null, submitted?.SubmittedAt,
            shifts.OrderBy(s => s.StartTime).ThenBy(s => s.ShiftCode)
                .Select(s => new AvailabilityShiftDto(s.Id, s.ShiftCode, s.Name, ShiftTime.Format(s.StartTime), ShiftTime.Format(s.EndTime), s.IsCrossDay))
                .ToList(),
            slots);
    }

    private static IReadOnlyList<AvailabilitySlotDto> ToDtos(IEnumerable<AvailabilitySlot> slots, IReadOnlySet<int> shiftIds) =>
        slots.Where(s => shiftIds.Contains(s.ShiftId))
            .OrderBy(s => s.WorkDate).ThenBy(s => s.ShiftId)
            .Select(s => new AvailabilitySlotDto(DateOnly.FromDateTime(s.WorkDate), s.ShiftId))
            .ToList();

    private static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);
}
