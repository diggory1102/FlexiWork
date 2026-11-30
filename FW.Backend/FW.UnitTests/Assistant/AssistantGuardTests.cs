using FW.Application.Common;
using FW.Application.Features.Assistant;

namespace FW.UnitTests.Assistant;

/// <summary>Câu hỏi số liệu phải được trả lời bằng dữ liệu tra từ công cụ, không phải theo trí nhớ của mô hình.</summary>
public class AssistantDataGuardTests
{
    private const string Quit = "Ai trong chi nhánh có dấu hiệu muốn nghỉ việc?";
    private const string Invented = "Có Trần Văn Bịa (rủi ro cao) và Lý Thị Đặt.";

    private static async Task<World> ManagerWorld()
    {
        var w = new World { User = TestUser.Manager(2, 1) };
        await w.NewScoring().RunAsync();
        return w;
    }

    [Fact]
    public async Task Follow_up_answered_from_memory_is_retried_without_history_until_the_tool_is_used()
    {
        var w = await ManagerWorld();
        w.Llm.CallTool("get_pending_requests", "{}").Say("Có đơn của Nguyễn Thị Lan đang chờ.")
             .Say(Invented)
             .CallTool("get_attrition_alerts", "{}").Say("Nguyễn Thị Lan cần được quan tâm.");
        var svc = w.NewAssistant();

        var first = await svc.ChatAsync(new ChatRequest(null, "Có đơn nào đang chờ tôi duyệt không?"));
        var reply = await svc.ChatAsync(new ChatRequest(first.ConversationId, Quit));

        Assert.Equal("Nguyễn Thị Lan cần được quan tâm.", reply.Reply);
        Assert.Equal(new[] { "get_attrition_alerts" }, reply.ToolsUsed);

        // Lần gọi lại chỉ còn lời nhắc hệ thống + câu hỏi, không mang theo câu trả lời cũ hay câu bịa
        var retry = w.Llm.Calls[3].Messages;
        Assert.DoesNotContain(retry, m => m.Role == "assistant");
        Assert.Equal(2, retry.TakeWhile(m => m.Role is "system" or "user").Count());
        Assert.Contains("get_attrition_alerts", retry[1].Content);

        var stored = await w.Store.GetRecentMessagesAsync(first.ConversationId, 10);
        Assert.DoesNotContain(stored, m => m.Content.Contains("Bịa"));
    }

    [Fact]
    public async Task Refusing_the_tool_twice_gives_a_safe_answer_instead_of_the_invented_one()
    {
        var w = await ManagerWorld();
        w.Llm.Say(Invented).Say("Vẫn là Trần Văn Bịa nhé.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, Quit));

        Assert.Equal(AssistantService.NoDataReply, reply.Reply);
        Assert.Empty(reply.ToolsUsed);
        Assert.Equal(2, w.Llm.Calls.Count);
        var stored = await w.Store.GetRecentMessagesAsync(reply.ConversationId, 10);
        Assert.Equal(AssistantService.NoDataReply, stored[1].Content);
    }

    [Fact]
    public async Task Invented_text_is_never_streamed_to_the_screen()
    {
        var w = await ManagerWorld();
        w.Llm.Say(Invented).CallTool("get_attrition_alerts", "{}").Say("Nguyễn Thị Lan cần được quan tâm.");

        var streamed = new System.Text.StringBuilder();
        ChatReply? done = null;
        await foreach (var e in w.NewAssistant().ChatStreamAsync(new ChatRequest(null, Quit)))
        {
            if (e is TextDeltaEvent d) streamed.Append(d.Text);
            if (e is DoneEvent x) done = x.Reply;
        }

        Assert.DoesNotContain("Bịa", streamed.ToString());
        Assert.Contains("Lan", streamed.ToString()); // câu trả lời sau khi đã tra cứu vẫn hiện dần
        Assert.Equal("Nguyễn Thị Lan cần được quan tâm.", done!.Reply);
    }

    [Fact]
    public async Task Employee_asking_who_wants_to_quit_gets_a_fixed_refusal()
    {
        var w = new World();
        w.Llm.Say(Invented);

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, Quit));

        Assert.Equal(AssistantService.ManagerOnlyReply, reply.Reply);
        Assert.Single(w.Llm.Calls);
    }

    [Theory]
    [InlineData("Xin chào")]
    [InlineData("Bạn là ai vậy?")]
    public async Task Small_talk_is_answered_in_one_call(string text)
    {
        var w = new World();
        w.Llm.Say("Chào bạn.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, text));

        Assert.Equal("Chào bạn.", reply.Reply);
        Assert.Single(w.Llm.Calls);
    }

    [Fact]
    public async Task Pending_list_never_tells_the_manager_to_press_a_button_that_does_not_exist()
    {
        var w = await ManagerWorld();
        w.Llm.CallTool("get_pending_requests", "{}")
             .Say("Có 1 đơn của **Nguyễn Thị Lan** đang chờ. Bạn có thể bấm nút \"Xác nhận\" để duyệt các đơn này.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Có đơn nào đang chờ tôi duyệt không?"));

        Assert.StartsWith("Có 1 đơn của Nguyễn Thị Lan đang chờ.", reply.Reply);
        Assert.DoesNotContain("Xác nhận", reply.Reply);
        Assert.Contains(ReplyCleaner.ApprovalHint, reply.Reply);
        Assert.Equal(2, w.Llm.Calls.Count); // không bị chốt soạn đơn bắt gọi lại
    }

    [Fact]
    public async Task Answer_about_attrition_does_not_send_the_manager_to_the_approval_page()
    {
        var w = await ManagerWorld();
        w.Llm.CallTool("get_attrition_alerts", "{}")
             .Say("Nguyễn Thị Lan cần được quan tâm. Nếu cần hỗ trợ thêm, hãy mở trang Duyệt đơn trên Web Admin.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, Quit));

        Assert.Equal("Nguyễn Thị Lan cần được quan tâm.", reply.Reply);
    }

    [Fact]
    public async Task Lookup_mentioning_a_sent_request_is_not_forced_into_a_draft()
    {
        var w = new World();
        w.Llm.CallTool("get_my_requests", "{}").Say("Bạn đã gửi đơn ngày 10/11, đơn đã được duyệt.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Đơn nghỉ của em được duyệt chưa?"));

        Assert.Equal(2, w.Llm.Calls.Count);
        Assert.Contains("đã được duyệt", reply.Reply);
    }

    [Fact]
    public async Task Earlier_answers_are_sent_back_together_with_the_tools_that_produced_them()
    {
        var w = new World();
        w.Llm.CallTool("get_my_leave_balance", "{\"year\":2026}").Say("Bạn còn 11 ngày phép.").Say("Không có chi.");
        var svc = w.NewAssistant();

        var first = await svc.ChatAsync(new ChatRequest(null, "Em còn mấy ngày phép?"));
        await svc.ChatAsync(new ChatRequest(first.ConversationId, "Cảm ơn nhé"));

        var sent = w.Llm.Calls[2].Messages;
        Assert.Equal(new[] { "system", "user", "assistant", "tool", "assistant", "user" }, sent.Select(m => m.Role));
        var call = Assert.Single(sent[2].ToolCalls!);
        Assert.Equal("get_my_leave_balance", call.Name);
        Assert.Equal(2026, call.Arguments["year"]!.GetValue<int>());
        // Số liệu cũ không được gửi lại: muốn trả lời thì phải tra mới
        Assert.Equal("get_my_leave_balance", sent[3].ToolName);
        Assert.DoesNotContain("remaining_days", sent[3].Content);
        Assert.Equal("Bạn còn 11 ngày phép.", sent[4].Content);
    }

    [Fact]
    public async Task Next_week_is_looked_up_in_full_even_when_the_model_asks_for_monday_only()
    {
        var w = new World();
        w.Llm.CallTool("get_my_schedule", "{\"from_date\":\"2026-11-23\",\"to_date\":\"2026-11-23\"}").Say("Đây là lịch.");

        await w.NewAssistant().ChatAsync(new ChatRequest(null, "Tuần sau em làm ca nào?"));

        var result = w.Llm.Calls[1].Messages.Single(m => m.Role == "tool").Content;
        Assert.Contains("\"from\":\"23/11/2026\"", result);
        Assert.Contains("\"to\":\"29/11/2026\"", result);
    }

    [Fact]
    public async Task Complete_leave_request_answered_with_a_question_is_retried_once()
    {
        var w = new World();
        w.Llm.Say("Bạn muốn nghỉ cả ngày hay một ca?")
             .CallTool("draft_leave_request", "{\"leave_type_id\":1,\"relative_day\":\"tomorrow\",\"reason\":\"việc nhà\"}")
             .Say("Bản nháp đây.");

        var reply = await w.NewAssistant().ChatAsync(new ChatRequest(null, "Cho em xin nghỉ ngày mai vì việc nhà"));

        Assert.Single(reply.Drafts);
        Assert.Equal(3, w.Llm.Calls.Count);
    }
}

public class DataQuestionDetectorTests
{
    [Theory]
    [InlineData("Ai trong chi nhánh có dấu hiệu muốn nghỉ việc?", "get_attrition_alerts")]
    [InlineData("Ai sắp nghỉ việc?", "get_attrition_alerts")]
    [InlineData("Cho tôi danh sách nhân sự cần quan tâm ở mức cao", "get_attrition_alerts")]
    [InlineData("Có đơn nào đang chờ tôi duyệt không?", "get_pending_requests")]
    [InlineData("Toàn công ty đang có bao nhiêu đơn chờ duyệt?", "get_pending_requests")]
    [InlineData("Đơn nghỉ của em được duyệt chưa?", "get_my_requests")]
    [InlineData("Cho em xem các đơn em đã gửi", "get_my_requests")]
    [InlineData("Em còn mấy ngày phép?", "get_my_leave_balance")]
    [InlineData("Quỹ phép của em còn lại bao nhiêu?", "get_my_leave_balance")]
    [InlineData("Năm nay em đã nghỉ phép bao nhiêu ngày rồi?", "get_my_leave_balance")]
    [InlineData("Em được tổng cộng bao nhiêu ngày phép năm?", "get_my_leave_balance")]
    [InlineData("Tháng này em được bao nhiêu công?", "get_my_timesheet")]
    [InlineData("Tháng 10 em được mấy công?", "get_my_timesheet")]
    [InlineData("Công tháng này của em đã chốt chưa?", "get_my_timesheet")]
    [InlineData("Em đi muộn tổng cộng bao nhiêu phút trong tháng này?", "get_my_timesheet")]
    [InlineData("Em còn thiếu bao nhiêu công so với công chuẩn tháng này?", "get_my_timesheet")]
    [InlineData("Tuần sau em làm ca nào?", "get_my_schedule")]
    [InlineData("Mai em có ca không?", "get_my_schedule")]
    [InlineData("Thứ 5 tuần này em làm mấy giờ?", "get_my_schedule")]
    [InlineData("Chủ nhật tuần này em có đi làm không?", "get_my_schedule")]
    [InlineData("Lịch làm việc 3 ngày tới của em thế nào?", "get_my_schedule")]
    [InlineData("Thứ 7 tuần này em làm ca gì?", "get_my_schedule")]
    [InlineData("Cho em xem lịch cả tuần này", "get_my_schedule")]
    public void Recognises_questions_that_need_data(string text, string tool) =>
        Assert.Contains(tool, DataQuestionDetector.ToolsFor(text));

    [Theory]
    [InlineData("Xin chào")]
    [InlineData("Hôm nay thời tiết thế nào?")]
    [InlineData("Viết giúp em một bài thơ về mùa thu")]
    [InlineData("Công ty mình có mấy chi nhánh?")]
    [InlineData("Cho em xin nghỉ ca sáng thứ 5 tuần này vì bận thi")]
    [InlineData("Em xin nghỉ không lương thứ 7 tuần này vì có việc riêng")]
    [InlineData("Cho em nghỉ việc riêng ngày mai, ai làm thay cũng được")]
    [InlineData("Em xin nghỉ cả ngày thứ 6 tuần này vì đi khám răng")]
    [InlineData("Em muốn đổi ca thứ 5 tuần này với Nam vì bận học")]
    [InlineData("Đăng ký giúp em OT tối mai từ 18h đến 21h để kiểm kho")]
    [InlineData("Hôm qua em đi muộn vì kẹt xe, làm đơn giải trình giúp em")]
    [InlineData("Cho em đổi sang xin nghỉ ngày kia, lý do giữ nguyên")]
    [InlineData("Cho em xem đơn xin nghỉ của chị Lan")]
    [InlineData("Còn tuần sau thì sao?")]
    public void Leaves_other_messages_alone(string text) => Assert.Empty(DataQuestionDetector.ToolsFor(text));
}

public class WholeWeekQuestionTests
{
    private static readonly DateOnly Today = new(2026, 11, 18); // Thứ Tư

    [Theory]
    [InlineData("Tuần sau em làm ca nào?", 23)]
    [InlineData("Còn tuần sau thì sao?", 23)]
    [InlineData("Lịch tuần tới của em", 23)]
    [InlineData("Cho em xem lịch cả tuần này", 16)]
    [InlineData("Tuần trước em làm những ca nào?", 9)]
    public void A_question_about_a_whole_week_covers_monday_to_sunday(string text, int monday) =>
        Assert.Equal((new DateOnly(2026, 11, monday), new DateOnly(2026, 11, monday + 6)), DateMentionExtractor.WholeWeek(text, Today));

    [Theory]
    [InlineData("Thứ 5 tuần sau em làm mấy giờ?")]
    [InlineData("Cuối tuần sau em có đi làm không?")]
    [InlineData("Lịch tuần này và tuần sau của em")]
    [InlineData("2 tuần tới em làm ca nào?")]
    [InlineData("Từ tuần sau trở đi em làm ca nào?")]
    [InlineData("Từ mai đến hết tuần sau em làm ca nào?")]
    [InlineData("Mai em có ca không?")]
    public void Other_ranges_are_left_to_the_model(string text) => Assert.Null(DateMentionExtractor.WholeWeek(text, Today));
}

public class ReplyCleanerTests
{
    [Theory]
    [InlineData("Có **Lê Công Dũng** và __Lan__.", "Có Lê Công Dũng và Lan.")]
    [InlineData("## Lịch ca\n* Ca sáng\n* Ca *chiều*", "Lịch ca\n- Ca sáng\n- Ca chiều")]
    [InlineData("Dùng `get_my_schedule` xem [tại đây](https://x.vn/a).", "Dùng get_my_schedule xem tại đây.")]
    [InlineData("3 * 4 = 12; mã dm_002@x.vn giữ nguyên", "3 * 4 = 12; mã dm_002@x.vn giữ nguyên")]
    public void Strips_markdown_symbols(string input, string expected) => Assert.Equal(expected, ReplyCleaner.PlainText(input));

    [Fact]
    public void Keeps_the_reply_untouched_when_there_is_no_button_sentence()
    {
        const string text = "Đơn đã được xác nhận.\n- Lan: 20/11";
        Assert.Equal((text, false), ReplyCleaner.WithoutConfirmButton(text));
    }

    [Theory]
    [InlineData("Có 2 đơn.\nHãy bấm nút \"Xác nhận\" để duyệt.", "Có 2 đơn.")]
    [InlineData("Có 2 đơn. Bạn bấm Xác nhận là xong. Cảm ơn bạn.", "Có 2 đơn. Cảm ơn bạn.")]
    public void Removes_only_the_sentence_about_the_button(string input, string expected) =>
        Assert.Equal((expected, true), ReplyCleaner.WithoutConfirmButton(input));

    [Theory]
    [InlineData("Có 2 đơn. Bạn có thể bấm vào từng đơn để xem chi tiết và xác nhận duyệt.")]
    [InlineData("Có 2 đơn.\n\nBạn có muốn duyệt bất kỳ đơn nào không?")]
    [InlineData("Có 2 đơn. Bạn muốn tôi duyệt đơn nào?")]
    public void While_listing_pending_requests_it_also_removes_the_invitation_to_approve_in_the_chat(string text)
    {
        Assert.Equal(("Có 2 đơn.", true), ReplyCleaner.WithoutConfirmButton(text, approving: true));
        Assert.Equal((text, false), ReplyCleaner.WithoutConfirmButton(text));
    }

    [Theory]
    [InlineData("Lan cần được quan tâm. Nếu cần hỗ trợ thêm, hãy mở trang Duyệt đơn trên Web Admin.", "Lan cần được quan tâm.", true)]
    [InlineData("Đơn của bạn đang chờ quản lý duyệt.", "Đơn của bạn đang chờ quản lý duyệt.", false)]
    public void Removes_the_pointer_to_the_approval_page(string input, string expected, bool removed) =>
        Assert.Equal((expected, removed), ReplyCleaner.WithoutApprovalPointer(input));

    [Theory]
    [InlineData("Hãy bấm nút \"Xác nhận\" để gửi.", true)]
    [InlineData("Bạn bấm “Xác nhận” nhé", true)]
    [InlineData("Bạn còn 11 ngày phép.", false)]
    public void Draft_claims_are_caught_even_with_quotes(string text, bool expected) =>
        Assert.Equal(expected, AssistantService.ClaimsDraftOrSubmission(text));

    [Theory]
    [InlineData("Cho em xin nghỉ ngày mai vì việc nhà", true)]
    [InlineData("Đăng ký OT ngày mai từ 18h đến 20h để kiểm kho", true)]
    [InlineData("Cho em xin nghỉ ngày mai", false)]
    [InlineData("Một ngày đẹp trời vì mai là 19/11", false)]
    public void Asked_back_despite_complete_works_on_whole_words(string text, bool expected) =>
        Assert.Equal(expected, AssistantService.AskedBackDespiteComplete(text, "Bạn nghỉ ca nào?", new DateOnly(2026, 11, 18)));
}
