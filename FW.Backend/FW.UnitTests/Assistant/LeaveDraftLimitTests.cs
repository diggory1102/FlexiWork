using FW.Application.Features.Assistant;
using FW.Domain.Services;

namespace FW.UnitTests.Assistant;

public class LeaveDraftLimitTests
{
    private static readonly DateOnly Start = new(2026, 11, 19);

    [Fact]
    public async Task Thirty_calendar_days_are_accepted()
    {
        var result = await new World().NewDraftService().BuildLeaveDraftAsync(
            3, new LeaveDraftRequest(1, Start, Start.AddDays(29), null, "vi?c ri?ng"), null);

        Assert.True(result.Ok, result.Message);
    }

    [Fact]
    public async Task Thirty_one_calendar_days_are_rejected_with_limit_message()
    {
        var result = await new World().NewDraftService().BuildLeaveDraftAsync(
            3, new LeaveDraftRequest(1, Start, Start.AddDays(30), null, "vi?c ri?ng"), null);

        Assert.False(result.Ok);
        Assert.Equal("range_too_long", result.Code);
        Assert.Equal("M\u1ed9t \u0111\u01a1n ch\u1ec9 ngh\u1ec9 t\u1ed1i \u0111a 30 ng\u00e0y li\u00ean ti\u1ebfp.", result.Message);
    }

    [Fact]
    public void Assistant_limit_matches_request_rules()
    {
        Assert.Equal(RequestRules.MaxLeaveDays, new AssistantOptions().MaxLeaveSpanDays);
    }
}
