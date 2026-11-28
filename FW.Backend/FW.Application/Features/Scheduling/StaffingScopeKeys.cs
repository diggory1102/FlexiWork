using FW.Application.Common.Exceptions;
using FW.Domain.Services;

namespace FW.Application.Features.Scheduling;

/// <summary>Đổi phạm vi áp dụng người dùng chọn thành khóa lưu trong CSDL — dùng chung cho hai loại định biên.</summary>
internal static class StaffingScopeKeys
{
    /// <param name="allowDefault">Định biên theo vị trí có thêm phạm vi "mọi ngày".</param>
    /// <param name="allowPast">Khi xóa thì cho phép ngày đã qua.</param>
    public static string Build(string scope, DateOnly? date, int? dayOfWeek, DateOnly today, bool allowDefault = false, bool allowPast = false)
    {
        switch (scope)
        {
            case StaffingScopes.Default when allowDefault:
                return PositionStaffing.DefaultKey;
            case StaffingScopes.Date:
            {
                var day = date ?? throw new BadRequestException("Vui lòng chọn ngày áp dụng.");
                if (!allowPast)
                {
                    if (day < today) throw new BadRequestException("Không đặt được ngoại lệ cho ngày đã qua.");
                    if (day.DayNumber - today.DayNumber > ScheduleService.MaxAdvanceDays)
                    {
                        throw new BadRequestException($"Chỉ đặt ngoại lệ trước tối đa {ScheduleService.MaxAdvanceDays} ngày.");
                    }
                }
                return ShiftStaffing.DateKey(day.ToDateTime(TimeOnly.MinValue));
            }
            case StaffingScopes.Weekday:
            {
                var iso = dayOfWeek ?? throw new BadRequestException("Vui lòng chọn thứ trong tuần.");
                if (iso is < 1 or > 7) throw new BadRequestException("Thứ trong tuần từ 1 (Thứ Hai) đến 7 (Chủ nhật).");
                return ShiftStaffing.WeekdayKey(iso);
            }
            default:
                throw new BadRequestException(allowDefault
                    ? "Phạm vi áp dụng không hợp lệ (default, weekday hoặc date)."
                    : "Phạm vi áp dụng không hợp lệ (date hoặc weekday).");
        }
    }

    /// <summary>Chiều ngược lại: khóa trong CSDL → (phạm vi, ngày, thứ).</summary>
    public static (string Scope, DateOnly? Date, int? DayOfWeek) Parse(string key)
    {
        if (key == PositionStaffing.DefaultKey) return (StaffingScopes.Default, null, null);
        if (key.StartsWith(ShiftStaffing.DatePrefix, StringComparison.Ordinal))
        {
            return (StaffingScopes.Date,
                DateOnly.TryParseExact(key[ShiftStaffing.DatePrefix.Length..], "yyyy-MM-dd", out var date) ? date : null, null);
        }
        return (StaffingScopes.Weekday, null, int.TryParse(key[ShiftStaffing.WeekdayPrefix.Length..], out var day) ? day : null);
    }
}
