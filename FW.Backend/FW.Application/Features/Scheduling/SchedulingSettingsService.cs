using System.ComponentModel.DataAnnotations;
using System.Globalization;
using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces.Persistence;
using FW.Domain.Services;

namespace FW.Application.Features.Scheduling;

/// <param name="AvailabilityDeadlineDay">Thứ hết hạn đăng ký lịch rảnh cho tuần sau (1 = Thứ Hai … 7 = Chủ nhật).</param>
/// <param name="AvailabilityDeadlineTime">Giờ hết hạn "HH:mm".</param>
public record SchedulingSettingsDto(
    int AvailabilityDeadlineDay,
    string AvailabilityDeadlineTime,
    int MaxShiftsPerDay,
    int PartTimeMaxWeeklyHours,
    int MinRestHours)
{
    public static SchedulingSettingsDto From(SchedulingSettings s) => new(
        s.AvailabilityDeadlineDay, ShiftTime.Format(s.AvailabilityDeadlineTime), s.MaxShiftsPerDay, s.PartTimeMaxWeeklyHours, s.MinRestHours);
}

public class SchedulingSettingsRequest
{
    [Range(1, 7, ErrorMessage = "Thứ hết hạn từ 1 (Thứ Hai) đến 7 (Chủ nhật).")]
    public int AvailabilityDeadlineDay { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập giờ hết hạn.")]
    [RegularExpression(@"^([01]\d|2[0-3]):[0-5]\d$", ErrorMessage = "Giờ hết hạn dạng HH:mm.")]
    public string AvailabilityDeadlineTime { get; set; } = string.Empty;

    [Range(1, SchedulingSettings.MaxShiftsPerDayLimit, ErrorMessage = "Số ca tối đa mỗi ngày từ 1 đến 3.")]
    public int MaxShiftsPerDay { get; set; }

    [Range(1, SchedulingSettings.MaxWeeklyHoursLimit, ErrorMessage = "Số giờ tối đa mỗi tuần từ 1 đến 72.")]
    public int PartTimeMaxWeeklyHours { get; set; }

    [Range(0, SchedulingSettings.MaxRestHoursLimit, ErrorMessage = "Số giờ nghỉ giữa hai ca từ 0 đến 16.")]
    public int MinRestHours { get; set; }
}

public interface ISchedulingSettingsService
{
    /// <summary>Tham số hiện hành; khóa nào chưa có hoặc ghi sai thì lấy giá trị mặc định.</summary>
    Task<SchedulingSettings> GetAsync(CancellationToken cancellationToken = default);

    Task<SchedulingSettings> UpdateAsync(SchedulingSettingsRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Cài đặt đăng ký lịch rảnh và tự phân ca (bảng system_settings). Quyền sửa: Admin/HR (giới hạn ở Controller).</summary>
public class SchedulingSettingsService : ISchedulingSettingsService
{
    private readonly ISystemSettingRepository _settings;
    private readonly IUnitOfWork _unitOfWork;

    public SchedulingSettingsService(ISystemSettingRepository settings, IUnitOfWork unitOfWork)
    {
        _settings = settings;
        _unitOfWork = unitOfWork;
    }

    public async Task<SchedulingSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        var d = SchedulingSettings.Default;
        return new SchedulingSettings(
            await IntAsync(SystemSettingKeys.AvailabilityDeadlineDay, 1, 7, d.AvailabilityDeadlineDay, cancellationToken),
            ParseTime(await _settings.GetValueAsync(SystemSettingKeys.AvailabilityDeadlineTime, cancellationToken)) ?? d.AvailabilityDeadlineTime,
            await IntAsync(SystemSettingKeys.MaxShiftsPerDay, 1, SchedulingSettings.MaxShiftsPerDayLimit, d.MaxShiftsPerDay, cancellationToken),
            await IntAsync(SystemSettingKeys.PartTimeMaxWeeklyHours, 1, SchedulingSettings.MaxWeeklyHoursLimit, d.PartTimeMaxWeeklyHours, cancellationToken),
            await IntAsync(SystemSettingKeys.MinRestHours, 0, SchedulingSettings.MaxRestHoursLimit, d.MinRestHours, cancellationToken));
    }

    public async Task<SchedulingSettings> UpdateAsync(SchedulingSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var time = ParseTime(request.AvailabilityDeadlineTime) ?? throw new BadRequestException("Giờ hết hạn dạng HH:mm.");
        Ensure(request.AvailabilityDeadlineDay, 1, 7, "Thứ hết hạn");
        Ensure(request.MaxShiftsPerDay, 1, SchedulingSettings.MaxShiftsPerDayLimit, "Số ca tối đa mỗi ngày");
        Ensure(request.PartTimeMaxWeeklyHours, 1, SchedulingSettings.MaxWeeklyHoursLimit, "Số giờ tối đa mỗi tuần");
        Ensure(request.MinRestHours, 0, SchedulingSettings.MaxRestHoursLimit, "Số giờ nghỉ giữa hai ca");

        var values = new (string Key, string Value)[]
        {
            (SystemSettingKeys.AvailabilityDeadlineDay, Text(request.AvailabilityDeadlineDay)),
            (SystemSettingKeys.AvailabilityDeadlineTime, ShiftTime.Format(time)),
            (SystemSettingKeys.MaxShiftsPerDay, Text(request.MaxShiftsPerDay)),
            (SystemSettingKeys.PartTimeMaxWeeklyHours, Text(request.PartTimeMaxWeeklyHours)),
            (SystemSettingKeys.MinRestHours, Text(request.MinRestHours))
        };
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var (key, value) in values) await _settings.SetValueAsync(key, value, cancellationToken: ct);
        }, cancellationToken);

        return await GetAsync(cancellationToken);
    }

    private async Task<int> IntAsync(string key, int min, int max, int fallback, CancellationToken cancellationToken)
    {
        var raw = await _settings.GetValueAsync(key, cancellationToken);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : fallback;
    }

    private static TimeSpan? ParseTime(string? raw) =>
        TimeOnly.TryParseExact(raw, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.ToTimeSpan() : null;

    private static void Ensure(int value, int min, int max, string label)
    {
        if (value < min || value > max) throw new BadRequestException($"{label} từ {min} đến {max}.");
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
