using FW.Domain.Entities;

namespace FW.Domain.Services;

/// <summary>Số người cần cho một chức vụ.</summary>
public record PositionHeadcount(int PositionId, int Headcount);

/// <summary>Định biên theo vị trí hiệu lực của một ô (ca, ngày).</summary>
/// <param name="ScopeKey">Phạm vi đang quyết định ("default", "dow:6", "date:…"); null = ô này chưa khai báo gì.</param>
/// <param name="Positions">Chỉ gồm chức vụ cần ít nhất 1 người.</param>
public record PositionRequirements(string? ScopeKey, IReadOnlyList<PositionHeadcount> Positions)
{
    public static PositionRequirements None { get; } = new(null, Array.Empty<PositionHeadcount>());

    public int Total => Positions.Sum(p => p.Headcount);
}

/// <summary>
/// Định biên theo vị trí và điều kiện đứng vị trí. Thứ tự ưu tiên giống <see cref="ShiftStaffing"/>: đúng ngày → theo thứ → mặc định;
/// bộ tìm thấy THAY THẾ hoàn toàn bộ chung hơn (không cộng dồn). Một người đứng được vị trí là chức vụ chính hoặc chức vụ kiêm nhiệm
/// của mình. Hàm thuần, không đụng CSDL.
/// </summary>
public static class PositionStaffing
{
    /// <summary>Khóa phạm vi "mọi ngày".</summary>
    public const string DefaultKey = "default";

    /// <param name="rows">Các dòng của CHÍNH ca và chi nhánh đang xét (có thể kèm cả ngày khác, hàm tự chọn đúng phạm vi).</param>
    public static PositionRequirements Resolve(IEnumerable<ShiftPositionRequirement> rows, DateTime date)
    {
        var byScope = rows.ToLookup(r => r.ScopeKey);
        foreach (var key in new[] { ShiftStaffing.DateKey(date), ShiftStaffing.WeekdayKey(ShiftStaffing.IsoDayOfWeek(date)), DefaultKey })
        {
            if (!byScope.Contains(key)) continue;
            return new PositionRequirements(key, byScope[key]
                .Where(r => r.Headcount > 0)
                .OrderBy(r => r.PositionId)
                .Select(r => new PositionHeadcount(r.PositionId, r.Headcount))
                .ToList());
        }
        return PositionRequirements.None;
    }

    /// <summary>
    /// Số người tối thiểu của một ô khi có cả tối thiểu chung (<see cref="ShiftStaffing"/>) lẫn định biên theo vị trí: lấy số LỚN HƠN.
    /// Tổng theo vị trí là phần bắt buộc đúng chức vụ; nếu tối thiểu chung cao hơn thì phần dư ai làm cũng được.
    /// </summary>
    public static int? EffectiveMin(int? staffingMin, PositionRequirements positions)
    {
        var total = positions.Total;
        if (total == 0) return staffingMin;
        return Math.Max(total, staffingMin ?? 0);
    }

    public static bool IsQualified(int? primaryPositionId, IEnumerable<int> secondaryPositionIds, int positionId) =>
        primaryPositionId == positionId || secondaryPositionIds.Contains(positionId);

    /// <summary>
    /// Vị trí của một ca sau khi đổi người làm: người nhận đứng được vị trí đang có thì giữ, không thì để trống
    /// (ca theo chức vụ chính của người nhận).
    /// </summary>
    /// <param name="assigned">Vị trí đã ghi trên ca (null = theo chức vụ chính của người cũ).</param>
    /// <returns>Giá trị mới để ghi vào ca.</returns>
    public static int? Transfer(int? assigned, int? oldPrimaryPositionId, int? newPrimaryPositionId, IEnumerable<int> newSecondaryPositionIds)
    {
        var effective = assigned ?? oldPrimaryPositionId;
        if (effective is not { } position || !IsQualified(newPrimaryPositionId, newSecondaryPositionIds, position)) return null;
        // Trước và sau đều "theo chức vụ chính" mà ra cùng một vị trí thì không cần ghi cứng
        return assigned is null && position == newPrimaryPositionId ? null : position;
    }
}
