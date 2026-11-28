namespace FW.Domain.Services;

/// <summary>
/// Tham số của việc đăng ký lịch rảnh và tự phân ca (lưu ở bảng system_settings).
/// </summary>
/// <param name="AvailabilityDeadlineDay">Thứ hết hạn đăng ký lịch rảnh cho tuần sau, kiểu ISO (1 = Thứ Hai … 7 = Chủ nhật).</param>
/// <param name="AvailabilityDeadlineTime">Giờ hết hạn trong ngày đó.</param>
/// <param name="MaxShiftsPerDay">Tự phân ca: số ca tối đa mỗi người mỗi ngày.</param>
/// <param name="PartTimeMaxWeeklyHours">Tự phân ca: số giờ tối đa mỗi tuần của nhân viên bán thời gian.</param>
/// <param name="MinRestHours">Tự phân ca: số giờ nghỉ tối thiểu giữa hai ca.</param>
public record SchedulingSettings(
    int AvailabilityDeadlineDay,
    TimeSpan AvailabilityDeadlineTime,
    int MaxShiftsPerDay,
    int PartTimeMaxWeeklyHours,
    int MinRestHours)
{
    public const int MaxShiftsPerDayLimit = 3;
    public const int MaxWeeklyHoursLimit = 72;
    public const int MaxRestHoursLimit = 16;

    /// <summary>12:00 Thứ Năm; 1 ca mỗi ngày; bán thời gian tối đa 40 giờ/tuần; nghỉ ít nhất 8 giờ giữa hai ca.</summary>
    public static SchedulingSettings Default { get; } = new(4, TimeSpan.FromHours(12), 1, 40, 8);
}
