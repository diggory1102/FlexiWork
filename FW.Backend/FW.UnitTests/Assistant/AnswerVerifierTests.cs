using FW.Application.Features.Assistant;

namespace FW.UnitTests.Assistant;

/// <summary>Ngày ca ghi trong câu trả lời phải khớp lịch đã tra. Tuần 07/12–13/12/2026 có ca Thứ Tư 09/12 và Thứ Sáu 11/12.</summary>
public class ScheduleAnswerTests
{
    private static readonly ScheduleFacts Week = new(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13), new[]
    {
        Shift(1, new DateOnly(2026, 12, 9)),
        Shift(2, new DateOnly(2026, 12, 11))
    });

    private static ScheduledShiftDto Shift(long id, DateOnly date) =>
        new(id, date, 1, "Ca sáng", new TimeSpan(8, 0, 0), new TimeSpan(12, 0, 0), 0.5m, "scheduled", 1);

    private static string? Check(string reply, params ScheduleFacts[] facts) =>
        AnswerVerifier.Correction(reply, facts.Length > 0 ? facts : new[] { Week });

    [Theory]
    [InlineData("Bạn có ca ngày 07/12 và 09/12.")]
    [InlineData("- Thứ Tư 07/12: Ca sáng\n- Thứ Sáu 09/12: Ca sáng")]
    [InlineData("- Thứ Sáu 09/12/2026: Ca sáng 08:00 đến 12:00")]
    [InlineData("- 09/12/2026 (Thứ Năm): Ca sáng")]
    [InlineData("Ngày 2026-12-07 bạn làm ca sáng.")]
    [InlineData("Bạn làm ca sáng ngày 7 tháng 12.")]
    [InlineData("Thứ Tư, ngày 10/12 bạn làm ca sáng.")]
    [InlineData("Bạn không có ca nào khác ngoài ngày 20/12.")]
    [InlineData("Thứ Hai 09/12 bạn không có ca.")]
    public void A_date_or_weekday_that_contradicts_the_schedule_is_replaced(string reply)
    {
        var corrected = Check(reply);

        Assert.NotNull(corrected);
        Assert.Contains("Thứ Tư 09/12/2026: Ca sáng, 08:00–12:00", corrected);
        Assert.Contains("Thứ Sáu 11/12/2026: Ca sáng, 08:00–12:00", corrected);
    }

    [Theory]
    [InlineData("Tuần sau (07/12 - 13/12) bạn làm:\n- Thứ Tư 09/12: Ca sáng 08:00 đến 12:00\n- Thứ Sáu 11/12/2026: Ca sáng")]
    [InlineData("Từ Thứ Hai 07/12/2026 đến Chủ nhật 13/12/2026 bạn có ca vào Thứ Tư và Thứ Sáu.")]
    [InlineData("Từ ngày 07/12/2026 đến ngày 13/12/2026, bạn có 2 ca: 09/12/2026 và 11/12/2026.")]
    [InlineData("Bạn làm ca sáng Thứ Tư (ngày 9 tháng 12) và Thứ Sáu.")]
    [InlineData("Chủ nhật 13/12 bạn không có ca nào. Bạn làm 09/12 (Thứ Tư).")]
    [InlineData("Bạn làm Thứ Tư và Thứ Sáu.")]
    public void A_faithful_answer_is_kept(string reply) => Assert.Null(Check(reply));

    [Fact]
    public void The_replacement_itself_passes_the_check() => Assert.Null(Check(Week.Describe()));

    [Fact]
    public void Working_hours_for_a_week_without_shifts_are_replaced()
    {
        var empty = Week with { Shifts = Array.Empty<ScheduledShiftDto>() };

        Assert.Contains("không có ca nào", Check("Thứ Hai bạn làm 08:00 đến 12:00.", empty));
        Assert.Null(Check("Bạn không có ca nào từ 07/12 đến 13/12.", empty));
        Assert.Null(Check(empty.Describe(), empty));
    }

    [Fact]
    public void Dates_from_two_lookups_are_both_accepted()
    {
        var thisWeek = new ScheduleFacts(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6),
            new[] { Shift(3, new DateOnly(2026, 12, 1)) });

        Assert.Null(Check("Tuần này bạn làm 01/12, tuần sau làm 09/12 và 11/12.", thisWeek, Week));
    }

    [Fact]
    public void A_shift_after_new_year_written_without_the_year_is_accepted()
    {
        var overNewYear = new ScheduleFacts(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 3),
            new[] { Shift(4, new DateOnly(2027, 1, 1)) });

        Assert.Null(Check("Bạn làm Thứ Sáu 01/01.", overNewYear));
    }
}

public class TimesheetAnswerTests
{
    private static TimesheetFacts Sheet(int late, int early) =>
        new(new TimesheetSummaryDto(2026, 11, 26m, 19.5m, late, early, 0m, 1m, 0m, "draft"));

    private static string? Check(string reply, int late = 58, int early = 86) =>
        AnswerVerifier.Correction(reply, new[] { Sheet(late, early) });

    [Theory]
    [InlineData("Bạn được 19,5 công và chưa đi muộn lần nào.")]
    [InlineData("Bạn chưa có phút đi muộn nào.")]
    [InlineData("Bạn không đi muộn hay về sớm.")]
    [InlineData("- Đi muộn: 0 phút")]
    [InlineData("- Đi muộn: Không")]
    [InlineData("Tổng số phút đi muộn là 85 phút.")]
    [InlineData("Bạn không về sớm.")]
    [InlineData("- Về sớm: 0 phút")]
    [InlineData("Bạn đi muộn 86 phút.")]
    [InlineData("Hiện tại chưa có giờ làm thêm, đi muộn hoặc nghỉ không lương.")]
    [InlineData("Hiện tại chưa có thêm thông tin về việc bạn đi muộn, về sớm hoặc làm thêm giờ.")]
    [InlineData("Bạn không có giờ làm thêm hay về sớm.")]
    public void Wrong_lateness_is_replaced_with_the_real_figures(string reply)
    {
        var corrected = Check(reply);

        Assert.NotNull(corrected);
        Assert.Contains("Đi muộn: 58 phút", corrected);
        Assert.Contains("Về sớm: 86 phút", corrected);
        Assert.Contains("19,5 / 26 công", corrected);
    }

    [Theory]
    [InlineData("Bạn đi muộn 58 phút và về sớm 86 phút.")]
    [InlineData("Số liệu chưa chốt, bạn đi muộn tổng cộng 58 phút.")]
    [InlineData("Số liệu chưa chốt và đi muộn 58 phút.")]
    [InlineData("Bạn CÓ đi muộn, tổng 58 phút.")]
    [InlineData("Bạn đi muộn 58 phút về sớm 86 phút.")]
    [InlineData("Bạn chưa có giờ làm thêm, đi muộn tổng cộng 58 phút.")]
    [InlineData("Bạn chưa có giờ làm thêm nhưng có đi muộn và về sớm.")]
    [InlineData("Không có ngày nghỉ không lương. Bạn đi muộn 58 phút.")]
    [InlineData("Hiện tại chưa có thông tin về giờ làm thêm hoặc nghỉ không lương.")]
    [InlineData("Bạn có 86 phút về sớm đi muộn 58 phút.")]
    [InlineData("Bạn được 19,5 công trên 26 công chuẩn.")]
    public void Right_lateness_is_kept(string reply) => Assert.Null(Check(reply));

    [Fact]
    public void Saying_there_was_no_lateness_is_kept_when_it_is_true() =>
        Assert.Null(Check("Bạn không đi muộn và không về sớm.", 0, 0));

    [Fact]
    public void Inventing_lateness_is_replaced() => Assert.NotNull(Check("Bạn đi muộn 5 phút.", 0, 0));

    [Fact]
    public void The_replacement_itself_passes_the_check()
    {
        Assert.Null(Check(Sheet(58, 86).Describe()));
        Assert.Null(Check(Sheet(0, 0).Describe(), 0, 0));
    }
}

public class PendingAnswerTests
{
    private static readonly PendingFacts Pending = new("chi nhánh của bạn", new[]
    {
        Request(1, "Lê Công Dũng", "Nghỉ phép năm", 1m),
        Request(2, "Trần Anh Bình", "Đơn xin đổi ca làm việc", 0m)
    });

    private static PendingRequestDto Request(int id, string name, string type, decimal days) =>
        new(id, id, name, type, new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 2), days, "Việc nhà.", new DateTime(2026, 11, 29));

    [Theory]
    [InlineData("1. Nghỉ phép năm ngày 02/12.\n2. Đổi ca ngày 02/12.")]
    [InlineData("Lê Công Dũng xin nghỉ ngày 02/12, còn một đơn đổi ca.")]
    [InlineData("Có 2 đơn đang chờ duyệt.")]
    public void A_list_missing_a_name_is_replaced(string reply)
    {
        var corrected = AnswerVerifier.Correction(reply, new[] { Pending });

        Assert.NotNull(corrected);
        Assert.Contains("1. Lê Công Dũng: Nghỉ phép năm, 02/12/2026, 1 ngày. Lý do: Việc nhà.", corrected);
        Assert.Contains("2. Trần Anh Bình: Đơn xin đổi ca làm việc, 02/12/2026. Lý do: Việc nhà.", corrected);
        Assert.EndsWith(ReplyCleaner.ApprovalHint, corrected);
    }

    [Fact]
    public void A_list_naming_everyone_is_kept() =>
        Assert.Null(AnswerVerifier.Correction("- LÊ CÔNG DŨNG: nghỉ phép.\n- Trần Anh Bình, đổi ca.", new[] { Pending }));

    [Fact]
    public void Nothing_is_checked_without_a_lookup() => Assert.Null(AnswerVerifier.Correction("Chào bạn ngày 31/12.", Array.Empty<AnswerFacts>()));
}

/// <summary>Bộ đối chiếu chạy trong luồng hỏi đáp: câu lưu và câu gửi về giao diện là câu đã sửa.</summary>
public class AnswerCorrectionFlowTests
{
    private const string NextWeek = "{\"from_date\":\"2026-11-23\",\"to_date\":\"2026-11-29\"}";

    [Fact]
    public async Task A_misdated_schedule_answer_is_replaced_in_the_reply_and_in_history()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", NextWeek).Say("Bạn làm Thứ Hai 25/11.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Tuần sau em làm ca nào?"));

        Assert.StartsWith("Lịch ca đã công bố của bạn từ 23/11/2026 đến 29/11/2026:", reply.Reply);
        var stored = await w.Store.GetRecentMessagesAsync(reply.ConversationId, 10);
        Assert.Equal(reply.Reply, stored[1].Content);
    }

    [Fact]
    public async Task The_final_streamed_answer_is_the_corrected_one()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", NextWeek).Say("Bạn làm Thứ Hai 25/11.");

        ChatReply? done = null;
        await foreach (var e in w.NewAssistant().ChatStreamAsync(new ChatRequest(null, "Tuần sau em làm ca nào?")))
            if (e is DoneEvent x) done = x.Reply;

        Assert.StartsWith("Lịch ca đã công bố của bạn", done!.Reply);
    }

    [Fact]
    public async Task A_pending_list_without_names_is_replaced()
    {
        var w = new World { User = TestUser.Manager(2, 1) };
        w.Llm.CallTool("get_pending_requests", "{}").Say("Có 1 đơn nghỉ việc riêng. Bạn bấm \"Xác nhận\" để duyệt.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Có đơn nào đang chờ tôi duyệt không?"));

        Assert.Contains("Nguyễn Thị Lan: Nghỉ việc riêng không hưởng lương", reply.Reply);
        Assert.DoesNotContain("Xác nhận", reply.Reply);
        Assert.EndsWith(ReplyCleaner.ApprovalHint, reply.Reply);
    }

    [Fact]
    public async Task A_faithful_answer_is_left_as_the_model_wrote_it()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", NextWeek).Say("Tuần sau bạn làm từ Thứ Hai 23/11 nhé.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Tuần sau em làm ca nào?"));

        Assert.Equal("Tuần sau bạn làm từ Thứ Hai 23/11 nhé.", reply.Reply);
    }

    [Theory]
    [InlineData("Chủ nhật tuần này em có đi làm không?", "2026-11-18", "22/11/2026")] // tra nhầm hôm nay
    [InlineData("Ngày 25/11 em làm ca nào?", "2026-11-18", "25/11/2026")]
    public async Task A_lookup_that_misses_the_day_asked_about_is_moved_to_that_day(string question, string modelDate, string expected)
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", $"{{\"from_date\":\"{modelDate}\",\"to_date\":\"{modelDate}\"}}").Say("Đây là lịch.");

        await w.NewAssistant().ChatAsync(new ChatRequest(null, question));

        var result = w.Llm.Calls[1].Messages.Single(m => m.Role == "tool").Content;
        Assert.Contains($"\"from\":\"{expected}\"", result);
        Assert.Contains($"\"to\":\"{expected}\"", result);
    }

    [Fact]
    public async Task A_lookup_that_contains_the_day_asked_about_keeps_the_models_range()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", NextWeek).Say("Đây là lịch.");

        await w.NewAssistant().ChatAsync(new ChatRequest(null, "Ngày 25/11 em làm ca nào?"));

        var result = w.Llm.Calls[1].Messages.Single(m => m.Role == "tool").Content;
        Assert.Contains("\"from\":\"23/11/2026\"", result);
        Assert.Contains("\"to\":\"29/11/2026\"", result);
    }

    [Fact]
    public async Task The_model_receives_dates_already_written_the_vietnamese_way()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", NextWeek).Say("Đây là lịch.");

        await w.NewAssistant().ChatAsync(new ChatRequest(null, "Tuần sau em làm ca nào?"));

        var result = w.Llm.Calls[1].Messages.Single(m => m.Role == "tool").Content;
        Assert.Contains("Thứ Hai 23/11/2026", result);
        Assert.DoesNotContain("2026-11-23", result);
    }
}
