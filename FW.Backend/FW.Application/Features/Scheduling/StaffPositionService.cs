using System.ComponentModel.DataAnnotations;
using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Common.Interfaces.Persistence;
using FW.Application.Common.Security;
using FW.Domain.Entities;
using FW.Domain.Enums;

namespace FW.Application.Features.Scheduling;

public record PositionRefDto(int Id, string Title);

/// <param name="Primary">Chức vụ chính trong hồ sơ; null = chưa gán.</param>
/// <param name="Secondary">Chức vụ kiêm nhiệm (không gồm chức vụ chính).</param>
public record StaffPositionDto(
    int UserId,
    string EmployeeCode,
    string FullName,
    string EmploymentType,
    PositionRefDto? Primary,
    IReadOnlyList<PositionRefDto> Secondary);

public class SecondaryPositionsRequest
{
    /// <summary>Toàn bộ chức vụ kiêm nhiệm (thay danh sách cũ); rỗng = không kiêm nhiệm.</summary>
    [Required(ErrorMessage = "Thiếu danh sách chức vụ kiêm nhiệm.")]
    [MaxLength(StaffPositionService.MaxSecondary, ErrorMessage = "Mỗi người tối đa 10 chức vụ kiêm nhiệm.")]
    public List<int> PositionIds { get; set; } = new();
}

public interface IStaffPositionService
{
    /// <summary>Nhân sự đang làm việc của chi nhánh kèm chức vụ chính và kiêm nhiệm.</summary>
    Task<IReadOnlyList<StaffPositionDto>> GetBranchAsync(int? branchId, CancellationToken cancellationToken = default);

    Task<StaffPositionDto> SetSecondaryAsync(int userId, SecondaryPositionsRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Chức vụ kiêm nhiệm: những vị trí một người làm thay được ngoài chức vụ chính, dùng khi xếp vị trí cho ca.
/// Quản lý khai báo cho nhân sự chi nhánh mình; Admin/HR cho mọi người. Không ảnh hưởng tới lương.
/// </summary>
public class StaffPositionService : IStaffPositionService
{
    public const int MaxSecondary = 10;

    private readonly IUserRepository _users;
    private readonly IPositionRepository _positions;
    private readonly IUserSecondaryPositionRepository _secondary;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;

    public StaffPositionService(IUserRepository users, IPositionRepository positions, IUserSecondaryPositionRepository secondary,
        IUnitOfWork unitOfWork, ICurrentUserService currentUser)
    {
        _users = users;
        _positions = positions;
        _secondary = secondary;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<StaffPositionDto>> GetBranchAsync(int? branchId, CancellationToken cancellationToken = default)
    {
        var branch = branchId ?? _currentUser.GetBranchScope() ?? throw new BadRequestException("Vui lòng chọn chi nhánh.");
        _currentUser.EnsureCanAccessBranch(branch);

        var ids = await _users.GetIdsByBranchAsync(branch, cancellationToken);
        var staff = (await _users.GetByIdsAsync(ids, cancellationToken))
            .Where(u => u.Status == UserStatus.Active)
            .OrderBy(u => u.FullName).ThenBy(u => u.EmployeeCode)
            .ToList();
        return await ToDtosAsync(staff, cancellationToken);
    }

    public async Task<StaffPositionDto> SetSecondaryAsync(int userId, SecondaryPositionsRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await _users.GetByIdAsync(userId, cancellationToken) ?? throw new NotFoundException("Nhân viên", userId);
        _currentUser.EnsureCanAccessBranch(user.BranchId);

        var ids = request.PositionIds.Distinct().ToList();
        if (ids.Count > MaxSecondary) throw new BadRequestException($"Mỗi người tối đa {MaxSecondary} chức vụ kiêm nhiệm.");
        if (user.PositionId is { } primary && ids.Contains(primary))
        {
            throw new BadRequestException("Chức vụ chính đã được tính sẵn, không cần khai báo là kiêm nhiệm.");
        }
        var existing = (await _positions.GetAllAsync(cancellationToken)).Select(p => p.Id).ToHashSet();
        if (ids.Any(id => !existing.Contains(id))) throw new BadRequestException("Chức vụ không tồn tại.");

        await _unitOfWork.ExecuteInTransactionAsync(
            ct => _secondary.ReplaceAsync(user.Id, ids, _currentUser.UserId, ct), cancellationToken);
        return (await ToDtosAsync(new[] { user }, cancellationToken))[0];
    }

    private async Task<IReadOnlyList<StaffPositionDto>> ToDtosAsync(IReadOnlyList<User> users, CancellationToken cancellationToken)
    {
        var titles = (await _positions.GetAllAsync(cancellationToken)).ToDictionary(p => p.Id, p => p.Title);
        var secondary = await _secondary.GetByUserIdsAsync(users.Select(u => u.Id), cancellationToken);
        PositionRefDto? Ref(int? id) => id is { } value && titles.TryGetValue(value, out var title) ? new PositionRefDto(value, title) : null;

        return users.Select(u => new StaffPositionDto(u.Id, u.EmployeeCode, u.FullName, u.EmploymentType, Ref(u.PositionId),
            (secondary.GetValueOrDefault(u.Id) ?? Array.Empty<int>())
                .Where(id => id != u.PositionId) // đổi chức vụ chính sang một chức vụ đang kiêm nhiệm thì không liệt kê hai lần
                .Select(id => Ref(id)!)
                .Where(r => r is not null)
                .ToList())).ToList();
    }
}
