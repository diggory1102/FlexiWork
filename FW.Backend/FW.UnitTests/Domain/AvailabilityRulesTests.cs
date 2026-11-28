using FW.Domain.Services;

namespace FW.UnitTests.Domain;

/// <summary>Tuần đăng ký lịch rảnh, hạn đăng ký và khoảng tuần còn sửa được.</summary>
public class AvailabilityRulesTests
{
    private static readonly SchedulingSettings Settings = SchedulingSettings.Default; // 12:00 Thứ Năm

    private static readonly DateTime Monday = new(2026, 11, 30);   // tuần hiện tại
    private static readonly DateTime NextMonday = new(2026, 12, 7);

    [Theory]
    [InlineData("2026-11-30")] // Thứ Hai
    [InlineData("2026-12-03")] // Thứ Năm
    [InlineData("2026-12-06")] // Chủ nhật vẫn thuộc tuần bắt đầu Thứ Hai trước đó
    public void Week_starts_on_the_monday_on_or_before_the_date(string date)
    {
        Assert.Equal(Monday, AvailabilityRules.WeekStart(DateTime.Parse(date).AddHours(23)));
    }

    [Fact]
    public void Only_mondays_are_week_starts()
    {
        Assert.True(AvailabilityRules.IsWeekStart(Monday));
        Assert.False(AvailabilityRules.IsWeekStart(Monday.AddDays(1)));
        Assert.False(AvailabilityRules.IsWeekStart(Monday.AddDays(-1)));
    }

    [Theory]
    [InlineData(1, "08:00", "2026-11-30 08:00")]
    [InlineData(4, "12:00", "2026-12-03 12:00")]
    [InlineData(7, "23:30", "2026-12-06 23:30")]
    public void Deadline_falls_in_the_week_before_the_registered_week(int day, string time, string expected)
    {
        var settings = Settings with { AvailabilityDeadlineDay = day, AvailabilityDeadlineTime = TimeSpan.Parse(time) };

        Assert.Equal(DateTime.Parse(expected), AvailabilityRules.Deadline(NextMonday, settings));
    }

    [Theory]
    [InlineData("2026-12-03 11:59", "2026-12-07")] // còn hạn → tuần sau
    [InlineData("2026-12-03 12:00", "2026-12-14")] // đúng giờ hạn là khóa → tuần sau nữa
    [InlineData("2026-12-06 22:00", "2026-12-14")]
    [InlineData("2026-12-07 00:00", "2026-12-14")] // sang tuần mới → lại là "tuần sau"
    public void Next_open_week_skips_the_week_whose_deadline_has_passed(string now, string expected)
    {
        Assert.Equal(DateTime.Parse(expected), AvailabilityRules.NextOpenWeek(DateTime.Parse(now), Settings));
    }

    [Fact]
    public void A_week_is_editable_until_its_deadline()
    {
        var before = new DateTime(2026, 12, 3, 11, 59, 59);

        Assert.Null(AvailabilityRules.ValidateEditable(NextMonday, before, Settings));
        var closed = AvailabilityRules.ValidateEditable(NextMonday, before.AddSeconds(1), Settings);
        Assert.Contains("hết hạn đăng ký tuần 07/12", closed);
        Assert.Contains("12:00 03/12", closed);
        Assert.Null(AvailabilityRules.ValidateEditable(NextMonday.AddDays(7), before.AddSeconds(1), Settings));
    }

    [Theory]
    [InlineData("2026-12-08", "Thứ Hai")]          // không phải Thứ Hai
    [InlineData("2026-11-30", "các tuần sắp tới")] // tuần đang diễn ra
    [InlineData("2026-11-23", "các tuần sắp tới")] // tuần đã qua
    [InlineData("2027-01-04", "tối đa 4 tuần")]    // quá xa
    public void Other_weeks_are_rejected_with_a_reason(string week, string reason)
    {
        var error = AvailabilityRules.ValidateEditable(DateTime.Parse(week), new DateTime(2026, 12, 1, 9, 0, 0), Settings);

        Assert.Contains(reason, error);
    }

    [Fact]
    public void The_fourth_week_ahead_is_still_open()
    {
        var last = Monday.AddDays(28);

        Assert.Equal(last, AvailabilityRules.LastOpenWeek(Monday.AddDays(2)));
        Assert.Null(AvailabilityRules.ValidateEditable(last, Monday.AddDays(2), Settings));
    }
}
