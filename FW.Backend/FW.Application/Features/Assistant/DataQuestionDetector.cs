using System.Text.RegularExpressions;

namespace FW.Application.Features.Assistant;

/// <summary>
/// Nhận ra câu hỏi cần SỐ LIỆU (lịch ca, công, phép, đơn từ, nhân sự cần quan tâm). Câu trả lời cho các câu này chỉ đáng tin
/// khi mô hình đã tra bằng công cụ: mô hình nhỏ hay trả lời luôn theo lịch sử hội thoại và bịa ra tên người, con số.
/// Cố ý chỉ bắt các mẫu câu rõ ràng — bỏ sót còn hơn ép nhầm một câu trò chuyện hay một yêu cầu soạn đơn.
/// </summary>
public static partial class DataQuestionDetector
{
    public const string Schedule = "get_my_schedule";
    public const string Timesheet = "get_my_timesheet";
    public const string LeaveBalance = "get_my_leave_balance";
    public const string MyRequests = "get_my_requests";
    public const string PendingRequests = "get_pending_requests";
    public const string AttritionAlerts = "get_attrition_alerts";

    /// <summary>Các công cụ có thể trả lời câu hỏi (gọi một trong số đó là đủ); rỗng = không phải câu hỏi số liệu.</summary>
    public static IReadOnlyList<string> ToolsFor(string? userText)
    {
        var s = RelativeDateResolver.Normalize(userText);
        // Hỏi về một người cụ thể ("lịch của chị Lan"): công cụ cá nhân chỉ trả dữ liệu của người hỏi, đừng ép gọi
        if (s.Length == 0 || OtherPersonRegex().IsMatch(s)) return Array.Empty<string>();

        var tools = new List<string>();
        if (AttritionRegex().IsMatch(s)) tools.Add(AttritionAlerts);
        if (PendingRegex().IsMatch(s))
        {
            tools.Add(PendingRequests);
            tools.Add(MyRequests);
        }
        if (MyRequestsRegex().IsMatch(s) && !tools.Contains(MyRequests)) tools.Add(MyRequests);
        if (LeaveBalanceRegex().IsMatch(s)) tools.Add(LeaveBalance);
        if (TimesheetRegex().IsMatch(s)) tools.Add(Timesheet);
        if (ScheduleRegex().IsMatch(s)) tools.Add(Schedule);
        return tools;
    }

    [GeneratedRegex(@"\bcua (?:anh|chi|ban|co|chu) (?!(?:em|toi|minh)\b)[a-z]+")]
    private static partial Regex OtherPersonRegex();

    // "ai có dấu hiệu muốn nghỉ việc", "nhân sự cần quan tâm" — "nghỉ việc riêng" là xin nghỉ, không tính
    [GeneratedRegex(@"\bcan quan tam\b|\bnguy co nghi\b|\b(?:ai|nguoi nao|nhan su nao|nhan vien nao|dau hieu|danh sach|canh bao)\b.*\bnghi viec\b(?! rieng)|\bnghi viec\b(?! rieng).*\b(?:la ai|nhung ai|nguoi nao)\b")]
    private static partial Regex AttritionRegex();

    [GeneratedRegex(@"\bcho (?:(?:toi|em|minh|anh|chi) )?duyet\b|\bcan (?:(?:toi|em|minh|anh|chi) )?duyet\b|\bdon (?:nao )?chua (?:duoc )?duyet\b")]
    private static partial Regex PendingRegex();

    [GeneratedRegex(@"\bdon\b.{0,40}?\b(?:duyet chua|duoc duyet|trang thai|bi tu choi|da gui)\b|\bduoc duyet chua\b|\b(?:xem|liet ke|danh sach)\b.{0,20}?\bdon\b.{0,20}?\bcua (?:em|toi|minh)\b")]
    private static partial Regex MyRequestsRegex();

    [GeneratedRegex(@"\bquy (?:ngay )?phep\b|\b(?:may|bao nhieu) ngay phep\b|\bngay phep\b.{0,30}?\b(?:may|bao nhieu|con lai)\b|\bnghi phep\b.{0,15}?\b(?:may|bao nhieu) ngay\b")]
    private static partial Regex LeaveBalanceRegex();

    // "mấy công", "bảng công", "công tháng này", "đi muộn bao nhiêu phút" — không bắt "công ty", "công việc"
    [GeneratedRegex(@"\b(?:may|bao nhieu) (?:ngay )?cong\b(?! (?:ty|viec))|\bbang cong\b|\bcong thang\b|\b(?:di muon|di tre|ve som|tang ca)\b.{0,40}?\b(?:may|bao nhieu)\b|\b(?:may|bao nhieu) (?:phut|gio|lan) (?:di muon|di tre|ve som|tang ca)\b")]
    private static partial Regex TimesheetRegex();

    [GeneratedRegex(@"\blich (?:ca|lam)\b|\bxem lich (?!ranh)|\b(?:ca nao|ca gi|may ca)\b|\bco ca\b.{0,20}?\bkhong\b|\blam may gio\b|\bco (?:phai )?di lam khong\b")]
    private static partial Regex ScheduleRegex();
}
