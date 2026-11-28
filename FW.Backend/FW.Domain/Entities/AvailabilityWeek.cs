using FW.Domain.Common;

namespace FW.Domain.Entities;

/// <summary>
/// Một nhân viên đã nộp lịch rảnh của một tuần (bảng availability_weeks). Có dòng này mà không có ô nào ở availability_slots
/// nghĩa là "bận cả tuần"; không có dòng nào nghĩa là "chưa đăng ký".
/// </summary>
public class AvailabilityWeek : BaseEntity<long>, IAuditableEntity
{
    public int UserId { get; set; }

    /// <summary>Thứ Hai của tuần đăng ký (chỉ dùng phần ngày).</summary>
    public DateTime WeekStart { get; set; }

    /// <summary>Lần nộp / sửa gần nhất.</summary>
    public DateTime SubmittedAt { get; set; }

    /// <summary>Do CSDL tự gán.</summary>
    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
