using System.ComponentModel.DataAnnotations;
using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Common.Security;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Domain.Services;

namespace FW.Application.Features.Scheduling;

/// <summary>Số người cần cho một chức vụ, kèm tên chức vụ.</summary>
public record PositionHeadcountDto(int PositionId, string PositionTitle, int Headcount);

/// <summary>Bộ định biên theo vị trí của một ca trong một phạm vi.</summary>
/// <param name="Scope">"default" (mọi ngày), "weekday" hoặc "date".</param>
public record PositionRequirementDto(
    int BranchId,
    int ShiftId,
    string ShiftCode,
    string ShiftName,
    string Scope,
    DateOnly? Date,
    int? DayOfWeek,
    int Total,
    IReadOnlyList<PositionHeadcountDto> Positions);

public class PositionHeadcountRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn chức vụ.")]
    public int PositionId { get; set; }

    [Range(0, PositionRequirementService.MaxHeadcount, ErrorMessage = "Số người mỗi chức vụ từ 0 đến 100.")]
    public int Headcount { get; set; }
}

/// <summary>Đặt (thay toàn bộ) định biên theo vị trí của một ca trong một phạm vi.</summary>
public class SavePositionRequirementRequest
{
    /// <summary>Bắt buộc với Admin/HR; Quản lý bỏ trống = chi nhánh của mình.</summary>
    public int? BranchId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn ca.")]
    public int ShiftId { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn phạm vi áp dụng.")]
    public string Scope { get; set; } = string.Empty;

    public DateOnly? Date { get; set; }

    [Range(1, 7, ErrorMessage = "Thứ trong tuần từ 1 (Thứ Hai) đến 7 (Chủ nhật).")]
    public int? DayOfWeek { get; set; }

    [Required(ErrorMessage = "Vui lòng khai báo ít nhất một chức vụ.")]
    [MinLength(1, ErrorMessage = "Vui lòng khai báo ít nhất một chức vụ.")]
    [MaxLength(PositionRequirementService.MaxPositions, ErrorMessage = "Tối đa 30 chức vụ cho một ca.")]
    public List<PositionHeadcountRequest> Positions { get; set; } = new();
}

/// <summary>Chỉ ra bộ định biên cần bỏ.</summary>
public class PositionRequirementKey
{
    public int? BranchId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn ca.")]
    public int ShiftId { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn phạm vi áp dụng.")]
    public string Scope { get; set; } = string.Empty;

    public DateOnly? Date { get; set; }
    public int? DayOfWeek { get; set; }
}

public interface IPositionRequirementService
{
    /// <summary>Bộ mặc định, theo thứ, và theo ngày từ hôm nay trở đi của chi nhánh.</summary>
    Task<IReadOnlyList<PositionRequirementDto>> GetAsync(int? branchId, CancellationToken cancellationToken = default);

    Task<PositionRequirementDto> SaveAsync(SavePositionRequirementRequest request, CancellationToken cancellationToken = default);

    /// <summary>Bỏ một bộ — ô đó quay về bộ chung hơn (theo thứ rồi mặc định).</summary>
    Task DeleteAsync(PositionRequirementKey key, CancellationToken cancellationToken = default);
}

/// <summary>
/// Định biên theo vị trí: mỗi ca của chi nhánh cần bao nhiêu người cho từng chức vụ (mặc định, theo thứ hoặc theo ngày —
/// xem <see cref="PositionStaffing"/>). Quản lý đặt cho chi nhánh mình; Admin/HR cho mọi chi nhánh. Đây là yêu cầu tối thiểu theo
/// chức vụ: xếp tay không bị chặn khi thừa hay thiếu một vị trí, giới hạn cứng vẫn là số người tối đa của ca.
/// </summary>
public class PositionRequirementService : IPositionRequirementService
{
    public const int MaxHeadcount = 100;
    public const int MaxPositions = 30;

    private readonly IShiftPositionRequirementRepository _requirements;
    private readonly IShiftStaffingRuleRepository _staffingRules;
    private readonly IShiftRepository _shifts;
    private readonly IBranchRepository _branches;
    private readonly IPositionRepository _positions;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly IDateTimeProvider _clock;

    public PositionRequirementService(
        IShiftPositionRequirementRepository requirements,
        IShiftStaffingRuleRepository staffingRules,
        IShiftRepository shifts,
        IBranchRepository branches,
        IPositionRepository positions,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IDateTimeProvider clock)
    {
        _requirements = requirements;
        _staffingRules = staffingRules;
        _shifts = shifts;
        _branches = branches;
        _positions = positions;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<IReadOnlyList<PositionRequirementDto>> GetAsync(int? branchId, CancellationToken cancellationToken = default)
    {
        var branch = ResolveBranchId(branchId);
        var rows = await _requirements.GetUpcomingAsync(branch, ToDateTime(_clock.Today), cancellationToken);
        if (rows.Count == 0) return Array.Empty<PositionRequirementDto>();

        var shifts = (await _shifts.GetAvailableForBranchAsync(branch, cancellationToken)).ToDictionary(s => s.Id);
        var titles = await TitlesAsync(cancellationToken);
        return rows.Where(r => shifts.ContainsKey(r.ShiftId))
            .GroupBy(r => (r.ShiftId, r.ScopeKey))
            .Select(g => ToDto(branch, shifts[g.Key.ShiftId], g.Key.ScopeKey, g.ToList(), titles))
            .OrderBy(d => shifts[d.ShiftId].StartTime).ThenBy(d => d.ShiftCode)
            .ThenBy(d => ScopeOrder(d.Scope)).ThenBy(d => d.DayOfWeek).ThenBy(d => d.Date)
            .ToList();
    }

    public async Task<PositionRequirementDto> SaveAsync(SavePositionRequirementRequest request, CancellationToken cancellationToken = default)
    {
        var branchId = ResolveBranchId(request.BranchId);
        var branch = await _branches.GetByIdAsync(branchId, cancellationToken) ?? throw new NotFoundException("Chi nhánh", branchId);
        if (branch.Status != BranchStatus.Active) throw new BadRequestException("Chi nhánh đã ngừng hoạt động.");

        var shift = (await _shifts.GetAvailableForBranchAsync(branchId, cancellationToken)).FirstOrDefault(s => s.Id == request.ShiftId)
                    ?? throw new BadRequestException("Ca không tồn tại hoặc không áp dụng cho chi nhánh này.");
        var key = StaffingScopeKeys.Build(request.Scope, request.Date, request.DayOfWeek, _clock.Today, allowDefault: true);

        if (request.Positions.Count == 0) throw new BadRequestException("Vui lòng khai báo ít nhất một chức vụ.");
        if (request.Positions.Count > MaxPositions) throw new BadRequestException($"Tối đa {MaxPositions} chức vụ cho một ca.");
        if (request.Positions.GroupBy(p => p.PositionId).Any(g => g.Count() > 1))
        {
            throw new BadRequestException("Mỗi chức vụ chỉ khai báo một lần.");
        }
        if (request.Positions.Any(p => p.Headcount is < 0 or > MaxHeadcount))
        {
            throw new BadRequestException($"Số người mỗi chức vụ từ 0 đến {MaxHeadcount}.");
        }

        var titles = await TitlesAsync(cancellationToken);
        if (request.Positions.Any(p => !titles.ContainsKey(p.PositionId))) throw new BadRequestException("Chức vụ không tồn tại.");

        var total = request.Positions.Sum(p => p.Headcount);
        var max = await MaxStaffForScopeAsync(branchId, shift, key, request.Date, cancellationToken);
        if (max is { } limit && total > limit)
        {
            throw new BadRequestException(
                $"Tổng theo vị trí là {total} người, vượt số tối đa {limit} người của ca trong phạm vi này. " +
                "Giảm số người hoặc nới số tối đa của ca trước.");
        }

        var rows = request.Positions.Select(p => new ShiftPositionRequirement
        {
            BranchId = branchId, ShiftId = shift.Id, ScopeKey = key, PositionId = p.PositionId, Headcount = p.Headcount,
            CreatedBy = _currentUser.UserId
        }).ToList();
        await _unitOfWork.ExecuteInTransactionAsync(
            ct => _requirements.ReplaceScopeAsync(branchId, shift.Id, key, rows, ct), cancellationToken);

        return ToDto(branchId, shift, key, rows, titles);
    }

    public async Task DeleteAsync(PositionRequirementKey key, CancellationToken cancellationToken = default)
    {
        var branchId = ResolveBranchId(key.BranchId);
        var scopeKey = StaffingScopeKeys.Build(key.Scope, key.Date, key.DayOfWeek, _clock.Today, allowDefault: true, allowPast: true);
        if (await _requirements.DeleteScopeAsync(branchId, key.ShiftId, scopeKey, cancellationToken) == 0)
        {
            throw new NotFoundException("Không tìm thấy định biên theo vị trí cần bỏ.");
        }
    }

    // ------------------------------------------------------------------

    /// <summary>Số tối đa đang áp dụng cho đúng phạm vi: ngày → ngoại lệ định biên của ngày đó; thứ → ngoại lệ của thứ đó; còn lại → mặc định của ca.</summary>
    private async Task<int?> MaxStaffForScopeAsync(int branchId, Shift shift, string key, DateOnly? date, CancellationToken cancellationToken)
    {
        if (key == PositionStaffing.DefaultKey) return shift.MaxStaff;
        if (key.StartsWith(ShiftStaffing.DatePrefix, StringComparison.Ordinal))
        {
            var day = ToDateTime(date!.Value);
            var rules = await _staffingRules.GetForRangeAsync(branchId, day, day, cancellationToken);
            return ShiftStaffing.Resolve(shift, rules.Where(r => r.ShiftId == shift.Id), day).Max;
        }
        var rule = await _staffingRules.GetByKeyAsync(branchId, shift.Id, key, cancellationToken);
        return rule is null ? shift.MaxStaff : rule.MaxStaff;
    }

    private int ResolveBranchId(int? requested)
    {
        var branchId = requested ?? _currentUser.GetBranchScope() ?? throw new BadRequestException("Vui lòng chọn chi nhánh.");
        _currentUser.EnsureCanAccessBranch(branchId);
        return branchId;
    }

    private async Task<IReadOnlyDictionary<int, string>> TitlesAsync(CancellationToken cancellationToken) =>
        (await _positions.GetAllAsync(cancellationToken)).ToDictionary(p => p.Id, p => p.Title);

    private static PositionRequirementDto ToDto(int branchId, Shift shift, string key, IReadOnlyList<ShiftPositionRequirement> rows,
        IReadOnlyDictionary<int, string> titles)
    {
        var (scope, date, dayOfWeek) = StaffingScopeKeys.Parse(key);
        var positions = rows.Where(r => titles.ContainsKey(r.PositionId))
            .Select(r => new PositionHeadcountDto(r.PositionId, titles[r.PositionId], r.Headcount))
            .OrderBy(p => p.PositionId)
            .ToList();
        return new PositionRequirementDto(branchId, shift.Id, shift.ShiftCode, shift.Name, scope, date, dayOfWeek,
            positions.Sum(p => p.Headcount), positions);
    }

    private static int ScopeOrder(string scope) => scope switch
    {
        StaffingScopes.Default => 0,
        StaffingScopes.Weekday => 1,
        _ => 2
    };

    private static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);
}
