using FW.Domain.Entities;
using FW.Domain.Services;

namespace FW.UnitTests.Domain;

/// <summary>Định biên theo vị trí (mặc định / theo thứ / theo ngày), người đứng được vị trí nào, và vị trí khi đổi ca.</summary>
public class PositionStaffingTests
{
    private const int Cashier = 4, Barista = 5, Server = 6;
    private static readonly DateTime Saturday = new(2026, 12, 5);
    private static readonly DateTime Friday = new(2026, 12, 4);

    private static ShiftPositionRequirement Row(string scope, int position, int headcount) =>
        new() { ScopeKey = scope, PositionId = position, Headcount = headcount };

    private static readonly ShiftPositionRequirement[] Rows =
    {
        Row("default", Barista, 2), Row("default", Cashier, 1),
        Row("dow:6", Barista, 3), Row("dow:6", Server, 2),
        Row("date:2026-12-12", Cashier, 1), Row("date:2026-12-12", Barista, 0)
    };

    [Theory]
    [InlineData("2026-12-04", "default", 3)]            // thứ Sáu: bộ mặc định
    [InlineData("2026-12-05", "dow:6", 5)]              // thứ Bảy: bộ theo thứ thay hẳn mặc định
    [InlineData("2026-12-12", "date:2026-12-12", 1)]    // đúng ngày thắng cả bộ theo thứ
    public void The_most_specific_scope_replaces_the_others(string date, string scope, int total)
    {
        var result = PositionStaffing.Resolve(Rows, DateTime.Parse(date));

        Assert.Equal(scope, result.ScopeKey);
        Assert.Equal(total, result.Total);
    }

    [Fact]
    public void A_scope_does_not_add_to_the_more_general_one()
    {
        var saturday = PositionStaffing.Resolve(Rows, Saturday);

        Assert.Equal(new[] { (Barista, 3), (Server, 2) }, saturday.Positions.Select(p => (p.PositionId, p.Headcount)));
    }

    [Fact]
    public void Zero_headcount_means_the_position_is_not_needed_in_that_scope()
    {
        var special = PositionStaffing.Resolve(Rows, new DateTime(2026, 12, 12));

        Assert.Equal(Cashier, Assert.Single(special.Positions).PositionId);

        var none = PositionStaffing.Resolve(Rows.Append(Row("date:2026-12-04", Barista, 0)), Friday);
        Assert.Equal("date:2026-12-04", none.ScopeKey);
        Assert.Empty(none.Positions); // ghi đè "không cần ai theo vị trí", không rơi về mặc định
    }

    [Fact]
    public void Without_rows_there_is_no_requirement()
    {
        var result = PositionStaffing.Resolve(Array.Empty<ShiftPositionRequirement>(), Friday);

        Assert.Same(PositionRequirements.None, result);
        Assert.Equal(0, result.Total);
    }

    [Theory]
    [InlineData(null, 3)] // không có tối thiểu chung → tổng theo vị trí
    [InlineData(1, 3)]    // tối thiểu chung thấp hơn → tổng theo vị trí
    [InlineData(5, 5)]    // tối thiểu chung cao hơn (ngày đông) → giữ số cao
    public void Effective_minimum_is_the_larger_of_general_minimum_and_position_total(int? general, int expected)
    {
        Assert.Equal(expected, PositionStaffing.EffectiveMin(general, PositionStaffing.Resolve(Rows, Friday)));
    }

    [Fact]
    public void Effective_minimum_stays_unchanged_without_position_requirements()
    {
        Assert.Null(PositionStaffing.EffectiveMin(null, PositionRequirements.None));
        Assert.Equal(2, PositionStaffing.EffectiveMin(2, PositionRequirements.None));
    }

    [Fact]
    public void A_person_qualifies_through_the_primary_or_a_secondary_position()
    {
        Assert.True(PositionStaffing.IsQualified(Cashier, Array.Empty<int>(), Cashier));
        Assert.True(PositionStaffing.IsQualified(Cashier, new[] { Barista }, Barista));
        Assert.True(PositionStaffing.IsQualified(null, new[] { Barista }, Barista));
        Assert.False(PositionStaffing.IsQualified(Cashier, new[] { Barista }, Server));
        Assert.False(PositionStaffing.IsQualified(null, Array.Empty<int>(), Cashier));
    }

    [Theory]
    // vị trí trên ca, chức vụ chính người cũ, chức vụ chính người nhận, kiêm nhiệm người nhận → vị trí sau đổi
    [InlineData(null, Cashier, Cashier, null, null)]       // cùng chức vụ chính → tiếp tục theo chức vụ chính
    [InlineData(null, Barista, Cashier, Barista, Barista)] // người nhận kiêm được vị trí cũ → ghi rõ để giữ
    [InlineData(null, Barista, Cashier, null, null)]       // không đứng được → theo chức vụ chính người nhận
    [InlineData(Barista, Cashier, Barista, null, Barista)] // vị trí đã ghi trên ca được giữ nguyên
    [InlineData(Barista, Cashier, Cashier, null, null)]    // người nhận không đứng được vị trí đã ghi
    [InlineData(null, null, Cashier, null, null)]          // người cũ chưa có chức vụ
    public void Swapping_keeps_the_position_only_when_the_new_person_can_stand_it(int? assigned, int? oldPrimary, int? newPrimary,
        int? newSecondary, int? expected)
    {
        var secondary = newSecondary is { } id ? new[] { id } : Array.Empty<int>();

        Assert.Equal(expected, PositionStaffing.Transfer(assigned, oldPrimary, newPrimary, secondary));
    }
}
