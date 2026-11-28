using FW.Domain.Common;

namespace FW.Domain.Entities;

/// <summary>
/// Số người cần cho một chức vụ trong một ca tại một chi nhánh (bảng shift_position_requirements). Các dòng cùng
/// (chi nhánh, ca, phạm vi) hợp thành một bộ định biên theo vị trí; bộ cụ thể nhất thay hẳn bộ chung hơn — xem <c>PositionStaffing.Resolve</c>.
/// </summary>
public class ShiftPositionRequirement : BaseEntity, IAuditableEntity
{
    public int BranchId { get; set; }
    public int ShiftId { get; set; }

    /// <summary>"default" (mọi ngày), "dow:1".."dow:7" (theo thứ) hoặc "date:yyyy-MM-dd" (một ngày).</summary>
    public string ScopeKey { get; set; } = string.Empty;

    public int PositionId { get; set; }

    /// <summary>Số người cần; 0 = phạm vi này không cần chức vụ đó.</summary>
    public int Headcount { get; set; }

    /// <summary>Người khai báo gần nhất; null nếu tài khoản đó đã bị xóa.</summary>
    public int? CreatedBy { get; set; }

    /// <summary>Do CSDL tự gán.</summary>
    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
