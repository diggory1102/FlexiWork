using System.Text.RegularExpressions;

namespace FW.Application.Features.Assistant;

/// <summary>Chỉnh câu trả lời của mô hình trước khi lưu và hiển thị.</summary>
public static partial class ReplyCleaner
{
    public const string ApprovalHint = "Để duyệt hoặc từ chối, bạn mở trang Duyệt đơn trên Web Admin.";

    /// <summary>Bỏ ký hiệu markdown: giao diện web và di động hiển thị chữ thuần nên "**Tên**" sẽ lộ nguyên dấu sao.</summary>
    public static string PlainText(string text)
    {
        var s = LinkRegex().Replace(text, "$1");
        s = BoldRegex().Replace(s, "$2");
        s = HeadingRegex().Replace(s, string.Empty);
        s = StarBulletRegex().Replace(s, "$1- ");
        s = ItalicRegex().Replace(s, "$1");
        s = CodeRegex().Replace(s, "$1");
        return s.Trim();
    }

    /// <summary>
    /// Bỏ các câu bảo người dùng bấm nút "Xác nhận" khi không hề có bản nháp (nút đó không tồn tại trên màn hình,
    /// VD mô hình bảo quản lý bấm "Xác nhận" để duyệt đơn). Trả về câu đã lọc và cho biết có bỏ câu nào không.
    /// </summary>
    /// <param name="approving">Đang trả lời về đơn chờ duyệt: bỏ thêm câu bảo bấm vào đơn / xác nhận duyệt ngay trong khung trợ lý.</param>
    public static (string Text, bool Removed) WithoutConfirmButton(string text, bool approving = false) =>
        RemoveSentences(text, n => ConfirmButtonRegex().IsMatch(n) || (approving && ApproveHereRegex().IsMatch(n)));

    /// <summary>
    /// Bỏ câu bảo mở trang Duyệt đơn trong câu trả lời không phải về đơn chờ duyệt: mô hình hay chép lời dẫn
    /// của câu trước (hoặc của lời nhắc) sang câu trả lời về chủ đề khác.
    /// </summary>
    public static (string Text, bool Removed) WithoutApprovalPointer(string text) =>
        RemoveSentences(text, n => ApprovalPageRegex().IsMatch(n));

    /// <summary>Bỏ từng câu mà bản không dấu, chỉ còn chữ và số của nó bị coi là thừa; giữ nguyên cách xuống dòng.</summary>
    private static (string Text, bool Removed) RemoveSentences(string text, Func<string, bool> unwanted)
    {
        var removed = false;
        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var kept = new List<string>();
            foreach (var sentence in SentenceRegex().Split(line))
            {
                if (unwanted(NonWordRegex().Replace(RelativeDateResolver.Normalize(sentence), " "))) removed = true;
                else kept.Add(sentence);
            }

            var joined = string.Join(" ", kept).Trim();
            // Dòng trống có sẵn thì giữ để không dính đoạn; dòng bị lọc hết thì bỏ
            if (joined.Length > 0 || line.Trim().Length == 0) lines.Add(joined);
        }

        return removed ? (string.Join('\n', lines).Trim(), true) : (text, false);
    }

    [GeneratedRegex(@"\[([^\]\n]+)\]\([^)\s]+\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1")]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"^[ \t]*#{1,6}[ \t]+", RegexOptions.Multiline)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^([ \t]*)\*[ \t]+", RegexOptions.Multiline)]
    private static partial Regex StarBulletRegex();

    [GeneratedRegex(@"(?<![\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?![\w*])")]
    private static partial Regex ItalicRegex();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex CodeRegex();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceRegex();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWordRegex();

    [GeneratedRegex(@"\b(?:nut|bam|nhan) (?:vao )?(?:nut )?xac nhan\b")]
    private static partial Regex ConfirmButtonRegex();

    [GeneratedRegex(@"\b(?:bam|nhan|nhap|click) (?:vao )?(?:tung|moi) don\b|\bxac nhan duyet\b|\bban (?:co )?muon (?:(?:toi|minh) )?(?:giup (?:ban )?)?duyet\b")]
    private static partial Regex ApproveHereRegex();

    [GeneratedRegex(@"\b(?:mo|vao|truy cap) (?:lai )?trang duyet don\b")]
    private static partial Regex ApprovalPageRegex();
}
