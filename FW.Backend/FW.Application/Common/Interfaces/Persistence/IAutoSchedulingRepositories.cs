using FW.Domain.Entities;

namespace FW.Application.Common.Interfaces.Persistence;

/// <summary>Một ô (ngày, ca) người đó làm được trong tuần đã nộp lịch rảnh (bảng availability_slots).</summary>
public class AvailabilitySlot
{
    public long WeekId { get; set; }
    public DateTime WorkDate { get; set; }
    public int ShiftId { get; set; }
}

/// <summary>Lịch rảnh theo tuần.</summary>
public interface IAvailabilityRepository
{
    /// <summary>Các lượt nộp của những nhân viên này cho tuần bắt đầu ngày <paramref name="weekStart"/> (ai chưa nộp thì không có dòng).</summary>
    Task<IReadOnlyList<AvailabilityWeek>> GetWeeksAsync(IEnumerable<int> userIds, DateTime weekStart, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AvailabilitySlot>> GetSlotsAsync(IEnumerable<long> weekIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ghi nhận lượt nộp của một tuần và thay toàn bộ ô đã chọn. Gọi trong transaction: dòng của tuần bị khóa tới khi commit nên
    /// hai lần bấm lưu cùng lúc chạy lần lượt.
    /// </summary>
    Task SaveAsync(int userId, DateTime weekStart, DateTime submittedAt, IReadOnlyCollection<(DateTime WorkDate, int ShiftId)> slots,
        CancellationToken cancellationToken = default);
}

/// <summary>Định biên theo vị trí. Mọi truy vấn bỏ qua dòng của chức vụ đã xóa.</summary>
public interface IShiftPositionRequirementRepository
{
    /// <summary>Dòng mặc định, theo thứ, và theo ngày nằm trong khoảng — đủ để tính định biên hiệu lực của khoảng đó.</summary>
    Task<IReadOnlyList<ShiftPositionRequirement>> GetForRangeAsync(int branchId, DateTime fromDate, DateTime toDate,
        CancellationToken cancellationToken = default);

    /// <summary>Dòng mặc định, theo thứ, và theo ngày từ <paramref name="fromDate"/> trở đi — danh sách đang còn hiệu lực.</summary>
    Task<IReadOnlyList<ShiftPositionRequirement>> GetUpcomingAsync(int branchId, DateTime fromDate, CancellationToken cancellationToken = default);

    /// <summary>Thay toàn bộ bộ định biên của một (chi nhánh, ca, phạm vi) — gọi trong transaction.</summary>
    Task ReplaceScopeAsync(int branchId, int shiftId, string scopeKey, IReadOnlyCollection<ShiftPositionRequirement> rows,
        CancellationToken cancellationToken = default);

    /// <returns>Số dòng đã xóa.</returns>
    Task<int> DeleteScopeAsync(int branchId, int shiftId, string scopeKey, CancellationToken cancellationToken = default);
}

/// <summary>Chức vụ kiêm nhiệm (bảng user_secondary_positions). Bỏ qua chức vụ đã xóa.</summary>
public interface IUserSecondaryPositionRepository
{
    /// <summary>Mã chức vụ kiêm nhiệm theo từng nhân viên; người không kiêm nhiệm thì không có khóa.</summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<int>>> GetByUserIdsAsync(IEnumerable<int> userIds, CancellationToken cancellationToken = default);

    /// <summary>Thay toàn bộ chức vụ kiêm nhiệm của một nhân viên — gọi trong transaction.</summary>
    Task ReplaceAsync(int userId, IReadOnlyCollection<int> positionIds, int? createdBy, CancellationToken cancellationToken = default);
}
