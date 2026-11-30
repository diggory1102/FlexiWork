using System.Text;
using FW.Application.Common;

namespace FW.Application.Features.Assistant;

/// <summary>
/// Số liệu một công cụ tra cứu đã trả cho mô hình, giữ lại để mã đối chiếu câu trả lời và tự soạn câu thay thế khi lệch.
/// </summary>
public abstract record AnswerFacts
{
    /// <summary>Câu trả lời soạn bằng mã từ chính số liệu này.</summary>
    public abstract string Describe();

    /// <summary>Một đơn chờ duyệt trên một dòng, tên nhân viên đứng đầu.</summary>
    public static string PendingLine(PendingRequestDto r)
    {
        var dates = r.StartDate == r.EndDate ? Vi.Date(r.StartDate) : $"{Vi.Date(r.StartDate)} đến {Vi.Date(r.EndDate)}";
        // Đơn đổi ca, giải trình không tính theo ngày nghỉ: không ghi "0 ngày"
        var days = r.DurationDays > 0 ? $", {Vi.Num(r.DurationDays)} ngày" : string.Empty;
        var reason = string.IsNullOrWhiteSpace(r.Reason) ? string.Empty : $". Lý do: {r.Reason.Trim().TrimEnd('.')}";
        return $"{r.EmployeeName}: {r.LeaveTypeName}, {dates}{days}{reason}";
    }
}

public sealed record ScheduleFacts(DateOnly From, DateOnly To, IReadOnlyList<ScheduledShiftDto> Shifts) : AnswerFacts
{
    public override string Describe()
    {
        var range = From == To ? $"ngày {Vi.DateWithWeekday(From)}" : $"từ {Vi.Date(From)} đến {Vi.Date(To)}";
        if (Shifts.Count == 0) return $"Bạn không có ca nào đã công bố {range} (có thể quản lý chưa công bố lịch).";

        var lines = Shifts.OrderBy(s => s.Date).ThenBy(s => s.StartTime)
            .Select(s => $"- {Vi.DateWithWeekday(s.Date)}: {s.ShiftName}, {Vi.Time(s.StartTime)}–{Vi.Time(s.EndTime)}");
        return $"Lịch ca đã công bố của bạn {range}:\n{string.Join('\n', lines)}";
    }
}

public sealed record TimesheetFacts(TimesheetSummaryDto Sheet) : AnswerFacts
{
    public override string Describe()
    {
        var t = Sheet;
        var state = t.Status is "locked" or "finalized" ? "đã chốt" : "tạm tính, chưa chốt";
        static string Minutes(int value) => value > 0 ? $"{value} phút" : "không";
        return new StringBuilder()
            .Append($"Công tháng {t.Month:00}/{t.Year} của bạn ({state}):")
            .Append($"\n- Công thực tế: {Vi.Num(t.ActualWorkDays, 2)} / {Vi.Num(t.StandardWorkDays, 2)} công")
            .Append($"\n- Đi muộn: {Minutes(t.TotalLateMinutes)}")
            .Append($"\n- Về sớm: {Minutes(t.TotalEarlyMinutes)}")
            .Append($"\n- Làm thêm giờ: {Vi.Num(t.OvertimeHours, 2)} giờ")
            .Append($"\n- Nghỉ có lương: {Vi.Num(t.PaidLeaveDays, 2)} ngày, không lương: {Vi.Num(t.UnpaidLeaveDays, 2)} ngày")
            .ToString();
    }
}

public sealed record PendingFacts(string Scope, IReadOnlyList<PendingRequestDto> Requests) : AnswerFacts
{
    public override string Describe()
    {
        if (Requests.Count == 0) return $"Hiện không có đơn nào đang chờ duyệt ({Scope}).";

        var lines = Requests.Select((r, i) => $"{i + 1}. {PendingLine(r)}.");
        return $"Danh sách {Requests.Count} đơn đang chờ duyệt ({Scope}):\n{string.Join('\n', lines)}\n{ReplyCleaner.ApprovalHint}";
    }
}
