using System.Text.RegularExpressions;

namespace FW.Application.Features.Assistant;

/// <summary>
/// Đối chiếu câu trả lời của mô hình với số liệu vừa tra. Mô hình nhỏ có lúc chép sai ngày ca, nói "chưa đi muộn" dù đã muộn,
/// hoặc liệt kê đơn mà bỏ tên người gửi. Gặp các trường hợp đó thì dùng câu do mã soạn.
/// Câu thay thế luôn đúng số liệu, nên bắt nhầm chỉ làm câu trả lời kém tự nhiên chứ không làm sai.
/// </summary>
public static partial class AnswerVerifier
{
    /// <summary>Câu thay thế khi câu trả lời lệch số liệu; null = giữ câu của mô hình.</summary>
    public static string? Correction(string reply, IReadOnlyList<AnswerFacts> facts)
    {
        var schedules = facts.OfType<ScheduleFacts>().ToList();
        var sheets = facts.OfType<TimesheetFacts>().Select(f => f.Sheet).ToList();
        var pending = facts.OfType<PendingFacts>().SelectMany(f => f.Requests).ToList();

        var wrong = (schedules.Count > 0 && !ScheduleMatches(reply, schedules))
                    || (sheets.Count > 0 && !LatenessMatches(reply, sheets))
                    || (pending.Count > 0 && !NamesEveryone(reply, pending));
        // Gọi một công cụ hai lần cho cùng số liệu thì chỉ nói một lần
        return wrong ? string.Join("\n\n", facts.Select(f => f.Describe()).Distinct()) : null;
    }

    /// <summary>
    /// Ngày ghi trong câu trả lời phải là ngày có ca (hoặc nằm trong khoảng đã tra, nếu câu đó nói không có ca),
    /// và thứ đi kèm phải đúng với lịch.
    /// </summary>
    private static bool ScheduleMatches(string reply, IReadOnlyList<ScheduleFacts> facts)
    {
        var shiftDates = facts.SelectMany(f => f.Shifts).Select(s => s.Date).ToHashSet();
        var text = IsoDateRegex().Replace(reply, "${d}/${m}/${y}");
        text = RelativeDateResolver.Normalize(DateDashRegex().Replace(text, " den "));
        text = WordDateRegex().Replace(text, m => $"{m.Groups["d"].Value}/{m.Groups["m"].Value}{(m.Groups["y"].Success ? "/" + m.Groups["y"].Value : string.Empty)}");

        if (shiftDates.Count == 0 && ClockRegex().IsMatch(text)) return false; // không có ca mà lại nêu giờ làm

        // Câu nhắc lại khoảng đã tra ("từ 07/12 đến 13/12") không phải là kể ngày có ca
        foreach (var f in facts.Where(f => f.From != f.To))
            text = Regex.Replace(text, DatePattern(f.From) + RangeJoin + DatePattern(f.To), " ");

        var start = facts.Min(f => f.From);
        foreach (var sentence in SentenceRegex().Split(text))
        {
            foreach (Match m in WeekdayBeforeDateRegex().Matches(sentence).Concat(WeekdayAfterDateRegex().Matches(sentence)))
            {
                if (ReadDate(m, start) is { } d && RelativeDateResolver.TryParseWeekday(m.Groups["w"].Value, out var day) && d.DayOfWeek != day)
                    return false;
            }

            var saysNoShift = NoShiftRegex().IsMatch(sentence);
            foreach (Match m in DateRegex().Matches(sentence))
            {
                if (ReadDate(m, start) is not { } d || shiftDates.Contains(d)) continue;
                if (!saysNoShift || !facts.Any(f => d >= f.From && d <= f.To)) return false;
            }
        }

        return true;
    }

    /// <summary>Ngày trong câu; không ghi năm thì lấy năm của khoảng đã tra (tháng nhỏ hơn tháng bắt đầu là sang năm sau).</summary>
    private static DateOnly? ReadDate(Match m, DateOnly start)
    {
        var day = int.Parse(m.Groups["d"].Value);
        var month = int.Parse(m.Groups["m"].Value);
        if (month is < 1 or > 12) return null;
        var year = m.Groups["y"].Success ? int.Parse(m.Groups["y"].Value) : month < start.Month ? start.Year + 1 : start.Year;
        if (year is < 2000 or > 2100) return null;
        // Ngày không tồn tại (31/11) coi như một ngày không có ca
        return day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : DateOnly.MinValue;
    }

    private static string DatePattern(DateOnly d) => $@"\b0?{d.Day}/0?{d.Month}(?:/{d.Year})?";

    private const string RangeJoin = @"\s*(?:den|toi)\s+(?:het\s+)?(?:(?:chu nhat|thu (?:hai|ba|tu|nam|sau|bay|[2-7]))[ ,]*)?(?:ngay\s+)?";

    /// <summary>Số phút đi muộn / về sớm nêu ra phải đúng, và không được nói "không" khi số phút lớn hơn 0.</summary>
    private static bool LatenessMatches(string reply, IReadOnlyList<TimesheetSummaryDto> sheets)
    {
        var late = sheets.All(t => t.TotalLateMinutes > 0);
        var early = sheets.All(t => t.TotalEarlyMinutes > 0);

        // Cả câu: "chưa có giờ làm thêm, đi muộn hoặc nghỉ không lương" phủ nhận qua nhiều vế
        foreach (var sentence in SentenceRegex().Split(reply))
        {
            var s = Words(sentence);
            if ((late && ListsLateAsNoneRegex().IsMatch(s)) || (early && ListsEarlyAsNoneRegex().IsMatch(s))) return false;
        }

        // Từng vế: số phút gắn với đúng loại
        foreach (var clause in ClauseRegex().Split(reply))
        {
            var s = Words(clause);
            if ((late && DeniesLateRegex().IsMatch(s)) || (early && DeniesEarlyRegex().IsMatch(s))) return false;
            if (!Quoted(LateMinutesRegex(), s, sheets.Select(t => t.TotalLateMinutes))) return false;
            if (!Quoted(EarlyMinutesRegex(), s, sheets.Select(t => t.TotalEarlyMinutes))) return false;
        }

        return true;
    }

    /// <summary>Bản không dấu, chỉ còn chữ và số.</summary>
    private static string Words(string text) => NonWordRegex().Replace(RelativeDateResolver.Normalize(text), " ").Trim();

    private static bool Quoted(Regex pattern, string clause, IEnumerable<int> real) =>
        pattern.Matches(clause).All(m => real.Contains(int.Parse(m.Groups["n"].Value)));

    private static bool NamesEveryone(string reply, IReadOnlyList<PendingRequestDto> requests)
    {
        var text = $" {Words(reply)} ";
        return requests.All(r => text.Contains($" {Words(r.EmployeeName)} ", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"\b(?<y>\d{4})-(?<m>\d{2})-(?<d>\d{2})\b")]
    private static partial Regex IsoDateRegex();

    // "ngày 9 tháng 12 năm 2026" (đã bỏ dấu)
    [GeneratedRegex(@"\b(?<d>\d{1,2}) thang (?<m>\d{1,2})\b(?: nam (?<y>\d{4}))?")]
    private static partial Regex WordDateRegex();

    // "07/12 - 13/12": dấu gạch nối hai ngày trên cùng một dòng
    [GeneratedRegex(@"(?<=\d)[ \t]*[-–—][ \t]*(?=(?:ngày[ \t]+)?\d{1,2}/)")]
    private static partial Regex DateDashRegex();

    [GeneratedRegex(@"\b\d{1,2}:\d{2}\b")]
    private static partial Regex ClockRegex();

    [GeneratedRegex(@"(?<=[.!?;])\s+|\n")]
    private static partial Regex SentenceRegex();

    [GeneratedRegex(@"(?<=[.!?;,])\s+|\n")]
    private static partial Regex ClauseRegex();

    [GeneratedRegex(@"\b(?<d>\d{1,2})/(?<m>\d{1,2})(?:/(?<y>\d{4}))?\b")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"\b(?<w>chu nhat|thu (?:hai|ba|tu|nam|sau|bay|[2-7]))[ ,(:]*(?:ngay )?(?<d>\d{1,2})/(?<m>\d{1,2})(?:/(?<y>\d{4}))?\b")]
    private static partial Regex WeekdayBeforeDateRegex();

    [GeneratedRegex(@"\b(?<d>\d{1,2})/(?<m>\d{1,2})(?:/(?<y>\d{4}))? ?\(\s*(?<w>chu nhat|thu (?:hai|ba|tu|nam|sau|bay|[2-7]))\b")]
    private static partial Regex WeekdayAfterDateRegex();

    [GeneratedRegex(@"\b(?:khong (?:co|phai|di lam|lam)|chua co|nghi)\b")]
    private static partial Regex NoShiftRegex();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWordRegex();

    [GeneratedRegex(@"\b(?:chua|khong)(?: (?:co|bi|tung|he|ghi nhan|phat sinh|bat ky|lan|phut|gio|nao|truong hop|so|thoi gian))* (?:di muon|di tre)\b|\b(?:di muon|di tre)(?: (?:la|tong cong|tong|so phut))* (?:khong|0)\b")]
    private static partial Regex DeniesLateRegex();

    // "không đi muộn hay về sớm" cũng là phủ nhận về sớm
    [GeneratedRegex(@"\b(?:chua|khong)(?: (?:co|bi|tung|he|ghi nhan|phat sinh|bat ky|lan|phut|gio|nao|truong hop|so|thoi gian|(?:di muon|di tre) (?:hay|va|hoac)))* ve som\b|\bve som(?: (?:la|tong cong|tong|so phut))* (?:khong|0)\b")]
    private static partial Regex DeniesEarlyRegex();

    // "chưa có ..., đi muộn ..." mà phía sau không nêu số phút nào; gặp "nhưng", "đã" thì vế sau là khẳng định
    [GeneratedRegex(@"\b(?:chua|khong) co\b(?:(?!\b(?:nhung|tuy nhien|ma|da)\b)[^0-9]){0,80}?\b(?:di muon|di tre)\b(?![^0-9]{0,25}[1-9])")]
    private static partial Regex ListsLateAsNoneRegex();

    [GeneratedRegex(@"\b(?:chua|khong) co\b(?:(?!\b(?:nhung|tuy nhien|ma|da)\b)[^0-9]){0,80}?\bve som\b(?![^0-9]{0,25}[1-9])")]
    private static partial Regex ListsEarlyAsNoneRegex();

    // Dạng "N phút đi muộn" chỉ tính khi sau đó không còn số: "đi muộn 58 phút về sớm 86 phút" thì 58 thuộc về đi muộn
    [GeneratedRegex(@"\b(?:di muon|di tre)(?: (?:la|tong cong|tong|so phut|khoang))* (?<n>\d+) phut\b|\b(?<n>\d+) phut (?:di muon|di tre)\b(?! (?:la )?\d)")]
    private static partial Regex LateMinutesRegex();

    [GeneratedRegex(@"\bve som(?: (?:la|tong cong|tong|so phut|khoang))* (?<n>\d+) phut\b|\b(?<n>\d+) phut ve som\b(?! (?:la )?\d)")]
    private static partial Regex EarlyMinutesRegex();
}
