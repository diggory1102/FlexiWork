namespace FW.Domain.Services;

/// <summary>
/// Quy tắc đăng ký lịch rảnh. Đơn vị đăng ký là một tuần Thứ Hai … Chủ nhật. Tuần bắt đầu ngày T hết hạn vào thứ / giờ đã cài đặt
/// của tuần ngay trước đó (mặc định 12:00 Thứ Năm); đúng giờ hạn trở đi là khóa. Chỉ đăng ký trước tối đa <see cref="MaxWeeksAhead"/> tuần.
/// Hàm thuần, không đụng CSDL.
/// </summary>
public static class AvailabilityRules
{
    public const int MaxWeeksAhead = 4;

    /// <summary>Thứ Hai của tuần chứa ngày này.</summary>
    public static DateTime WeekStart(DateTime date) => date.Date.AddDays(1 - ShiftStaffing.IsoDayOfWeek(date));

    public static bool IsWeekStart(DateTime date) => date.DayOfWeek == DayOfWeek.Monday;

    /// <summary>Thời điểm khóa đăng ký của tuần bắt đầu ngày <paramref name="weekStart"/>.</summary>
    public static DateTime Deadline(DateTime weekStart, SchedulingSettings settings) =>
        weekStart.Date.AddDays(-7 + settings.AvailabilityDeadlineDay - 1) + settings.AvailabilityDeadlineTime;

    /// <summary>Tuần sớm nhất còn đăng ký được: tuần sau, hoặc tuần sau nữa nếu tuần sau đã hết hạn.</summary>
    public static DateTime NextOpenWeek(DateTime now, SchedulingSettings settings)
    {
        var next = WeekStart(now).AddDays(7);
        return now < Deadline(next, settings) ? next : next.AddDays(7);
    }

    public static DateTime LastOpenWeek(DateTime now) => WeekStart(now).AddDays(7 * MaxWeeksAhead);

    /// <returns>Lý do không đăng ký / sửa được lịch rảnh của tuần này; null nếu được.</returns>
    public static string? ValidateEditable(DateTime weekStart, DateTime now, SchedulingSettings settings)
    {
        if (!IsWeekStart(weekStart)) return "Tuần đăng ký phải bắt đầu từ Thứ Hai.";
        if (weekStart.Date <= WeekStart(now)) return "Chỉ đăng ký lịch rảnh cho các tuần sắp tới.";
        var deadline = Deadline(weekStart, settings);
        if (now >= deadline)
        {
            return $"Đã hết hạn đăng ký tuần {weekStart:dd/MM} (hạn {deadline:HH:mm dd/MM}). Có việc đột xuất thì dùng đơn nghỉ hoặc đổi ca.";
        }
        if (weekStart.Date > LastOpenWeek(now)) return $"Chỉ đăng ký trước tối đa {MaxWeeksAhead} tuần.";
        return null;
    }
}
