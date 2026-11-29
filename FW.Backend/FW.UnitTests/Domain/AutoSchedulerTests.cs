using FW.Domain.Entities;
using FW.Domain.Services;

namespace FW.UnitTests.Domain;

/// <summary>Tự phân ca một tuần: nhu cầu theo vị trí, điều kiện của từng người và cách chọn người.</summary>
public class AutoSchedulerTests
{
    private const int Cashier = 4, Barista = 5, Server = 6;
    private static readonly DateTime Monday = new(2026, 12, 7);

    private static readonly Shift Morning = NewShift(1, 8, 12);
    private static readonly Shift Afternoon = NewShift(2, 13, 17);
    private static readonly Shift Evening = NewShift(3, 16, 0);          // kết thúc đúng 24:00
    private static readonly Shift Night = NewShift(4, 22, 6);
    private static readonly Shift FullDay = NewShift(5, 8, 17, breakMinutes: 60); // 8 giờ công

    private static Shift NewShift(int id, int startHour, int endHour, int breakMinutes = 0) => new()
    {
        Id = id, ShiftCode = $"S{id}", Name = $"Ca {id}",
        StartTime = TimeSpan.FromHours(startHour), EndTime = TimeSpan.FromHours(endHour), BreakMinutes = breakMinutes
    };

    private static DateTime Day(int offset) => Monday.AddDays(offset);

    private static AutoStaffMember FullTime(int id, int? position, params int[] secondary) =>
        new(id, false, position, secondary, null, new HashSet<DateTime>());

    private static AutoStaffMember PartTime(int id, int? position, params int[] secondary) =>
        new(id, true, position, secondary, null, new HashSet<DateTime>());

    private static AutoStaffMember Registered(AutoStaffMember person, params (int Day, Shift Shift)[] slots) =>
        person with { Available = slots.Select(s => (Day(s.Day), s.Shift.Id)).ToHashSet() };

    private static AutoStaffMember OnLeave(AutoStaffMember person, params int[] days) =>
        person with { LeaveDates = days.Select(Day).ToHashSet() };

    private static AutoSlot Slot(int day, Shift shift, params (int Position, int Count)[] need) =>
        new(shift, Day(day), new PositionRequirements(need.Length == 0 ? null : PositionStaffing.DefaultKey,
            need.Select(n => new PositionHeadcount(n.Position, n.Count)).ToList()), null, null);

    private static AutoSlot Anyone(int day, Shift shift, int min, int? max = null) =>
        new(shift, Day(day), PositionRequirements.None, min, max);

    private static AutoExistingShift Existing(int userId, int day, Shift shift, int? position = null, bool fillsSlot = true) =>
        new(userId, shift, Day(day), position, fillsSlot);

    private static AutoPlan Plan(AutoSlot[] slots, AutoStaffMember[] staff, params AutoExistingShift[] existing) =>
        AutoScheduler.Plan(Monday, slots, staff, existing, SchedulingSettings.Default);

    private static (int User, int Day, int Shift)[] Picks(AutoPlan plan) =>
        plan.Assignments.Select(a => (a.UserId, (a.Date - Monday).Days, a.Shift.Id)).ToArray();

    [Fact]
    public void A_position_goes_to_its_primary_holder_before_a_secondary_one()
    {
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 1)) },
            new[] { FullTime(1, Cashier, Barista), FullTime(2, Barista) });

        var pick = Assert.Single(plan.Assignments);
        Assert.Equal(2, pick.UserId);
        Assert.Equal(Barista, pick.FillsPositionId);
        Assert.Null(pick.PositionId); // đúng chức vụ chính thì không cần ghi vị trí lên ca
        Assert.False(pick.IsSecondary);
    }

    [Fact]
    public void A_secondary_holder_covers_the_position_and_it_is_recorded_on_the_shift()
    {
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 1)) }, new[] { FullTime(1, Cashier, Barista) });

        var pick = Assert.Single(plan.Assignments);
        Assert.Equal(Barista, pick.PositionId);
        Assert.True(pick.IsSecondary);
    }

    [Fact]
    public void The_position_with_the_fewest_candidates_is_filled_first()
    {
        // Người 1 làm được cả hai, người 2 chỉ thu ngân: pha chế phải lấy người 1
        var plan = Plan(new[] { Slot(0, Morning, (Cashier, 1), (Barista, 1)) },
            new[] { FullTime(1, Cashier, Barista), FullTime(2, Cashier) });

        Assert.Equal(1, plan.Assignments.Single(a => a.FillsPositionId == Barista).UserId);
        Assert.Equal(2, plan.Assignments.Single(a => a.FillsPositionId == Cashier).UserId);
        Assert.Empty(Assert.Single(plan.Slots).Shortages);
    }

    [Fact]
    public void A_missing_position_is_left_empty_and_the_reasons_are_reported()
    {
        // Cần 2 pha chế, 1 thu ngân, 1 chạy bàn; ngày đó chỉ 1 pha chế đi được
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 2), (Cashier, 1), (Server, 1)) },
            new[]
            {
                FullTime(1, Barista), OnLeave(FullTime(2, Barista), 0), Registered(PartTime(3, Barista)),
                FullTime(4, Cashier), FullTime(5, Server), FullTime(6, Server)
            });

        var slot = Assert.Single(plan.Slots);
        Assert.Equal(4, slot.Required);
        Assert.Equal(3, slot.Assigned.Count); // không lấy người sai vị trí để đủ số
        var shortage = Assert.Single(slot.Shortages);
        Assert.Equal((Barista, 1), (shortage.PositionId, shortage.Missing));
        Assert.Equal(1, shortage.Blocked[AutoBlock.OnLeave]);
        Assert.Equal(1, shortage.Blocked[AutoBlock.NotAvailable]);
        Assert.Equal(1, shortage.Blocked[AutoBlock.AlreadyInSlot]);
    }

    [Fact]
    public void A_position_nobody_holds_is_short_without_any_reason()
    {
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 1)) }, new[] { FullTime(1, Cashier) });

        var shortage = Assert.Single(Assert.Single(plan.Slots).Shortages);
        Assert.Empty(shortage.Blocked);
    }

    [Fact]
    public void Registered_staff_only_get_the_slots_they_registered()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1), Anyone(1, Morning, 1), Anyone(1, Afternoon, 1) },
            new[] { Registered(PartTime(1, Barista), (1, Afternoon)) });

        Assert.Equal(new[] { (1, 1, Afternoon.Id) }, Picks(plan));
        Assert.Equal(1, plan.Slots[0].Shortages.Single().Blocked[AutoBlock.NotAvailable]);
    }

    [Fact]
    public void Part_timers_who_did_not_register_are_never_assigned()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1) }, new[] { PartTime(1, Barista) });

        Assert.Empty(plan.Assignments);
        Assert.Equal(1, plan.Slots[0].Shortages.Single().Blocked[AutoBlock.PartTimeNotRegistered]);
    }

    [Fact]
    public void A_registered_person_is_preferred_over_an_unregistered_one()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1) },
            new[] { FullTime(1, Barista), Registered(FullTime(2, Barista), (0, Morning)) });

        Assert.Equal(2, Assert.Single(plan.Assignments).UserId);
    }

    [Fact]
    public void An_unregistered_full_timer_keeps_one_day_off()
    {
        var slots = Enumerable.Range(0, 7).Select(d => Anyone(d, Morning, 1)).ToArray();

        var plan = Plan(slots, new[] { FullTime(1, Barista) });

        Assert.Equal(AutoScheduler.MaxDaysPerWeekWhenUnregistered, plan.Assignments.Count());
        var shortage = plan.Slots.SelectMany(s => s.Shortages).Single();
        Assert.Equal(1, shortage.Blocked[AutoBlock.WeeklyDays]);
    }

    [Fact]
    public void A_full_timer_who_registered_every_day_can_work_all_of_them()
    {
        var slots = Enumerable.Range(0, 7).Select(d => Anyone(d, Morning, 1)).ToArray();
        var person = Registered(FullTime(1, Barista), Enumerable.Range(0, 7).Select(d => (d, Morning)).ToArray());

        var plan = Plan(slots, new[] { person });

        Assert.Equal(7, plan.Assignments.Count());
    }

    [Fact]
    public void Approved_leave_blocks_the_day_even_when_registered()
    {
        var person = OnLeave(Registered(FullTime(1, Barista), (0, Morning), (1, Morning)), 0);

        var plan = Plan(new[] { Anyone(0, Morning, 1), Anyone(1, Morning, 1) }, new[] { person });

        Assert.Equal(new[] { (1, 1, Morning.Id) }, Picks(plan));
    }

    [Fact]
    public void Nobody_gets_a_second_shift_on_the_same_day()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1), Anyone(0, Afternoon, 1) }, new[] { FullTime(1, Barista) });

        Assert.Single(plan.Assignments);
        Assert.Equal(1, plan.Slots[1].Shortages.Single().Blocked[AutoBlock.DailyLimit]);
    }

    [Fact]
    public void A_shift_needs_enough_rest_after_the_previous_one()
    {
        // Ca đêm thứ Hai kết thúc 06:00 thứ Ba: ca 08:00 thứ Ba chỉ cách 2 giờ
        var plan = Plan(new[] { Anyone(1, Morning, 1) }, new[] { FullTime(1, Barista) }, Existing(1, 0, Night));

        Assert.Empty(plan.Assignments);
        Assert.Equal(1, plan.Slots[0].Shortages.Single().Blocked[AutoBlock.Rest]);
    }

    [Fact]
    public void Exactly_the_minimum_rest_is_enough()
    {
        // 24:00 thứ Hai → 08:00 thứ Ba = đúng 8 giờ
        var plan = Plan(new[] { Anyone(1, Morning, 1) }, new[] { FullTime(1, Barista) }, Existing(1, 0, Evening));

        Assert.Single(plan.Assignments);
    }

    [Fact]
    public void Shifts_just_outside_the_week_count_for_rest()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1), Anyone(6, Night, 1) }, new[] { FullTime(1, Barista) },
            Existing(1, -1, Night, fillsSlot: false),   // Chủ nhật tuần trước, tan 06:00 thứ Hai
            Existing(1, 7, Morning, fillsSlot: false)); // thứ Hai tuần sau, vào 08:00

        Assert.Empty(plan.Assignments);
        Assert.All(plan.Slots, s => Assert.Equal(1, s.Shortages.Single().Blocked[AutoBlock.Rest]));
    }

    [Fact]
    public void A_part_timer_stops_at_the_weekly_hour_cap()
    {
        var days = Enumerable.Range(0, 7).ToArray();
        var person = Registered(PartTime(1, Barista), days.Select(d => (d, FullDay)).ToArray());

        var plan = Plan(days.Select(d => Anyone(d, FullDay, 1)).ToArray(), new[] { person });

        Assert.Equal(5, plan.Assignments.Count()); // 5 × 8 giờ = 40
        Assert.Equal(2, plan.Slots.SelectMany(s => s.Shortages).Count(x => x.Blocked.ContainsKey(AutoBlock.WeeklyHours)));
    }

    [Fact]
    public void People_already_scheduled_are_subtracted_from_the_need()
    {
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 2)) },
            new[] { FullTime(1, Barista), FullTime(2, Barista) },
            Existing(1, 0, Morning, Barista));

        var slot = Assert.Single(plan.Slots);
        Assert.Equal(1, slot.Existing);
        Assert.Equal(2, Assert.Single(slot.Assigned).UserId);
        Assert.Empty(slot.Shortages);
    }

    [Fact]
    public void A_general_minimum_above_the_positions_can_be_filled_by_anyone()
    {
        var slot = Slot(0, Morning, (Barista, 1)) with { MinStaff = 3 };

        // Đã có một người chạy bàn: tính vào phần "ai cũng được"
        var plan = Plan(new[] { slot }, new[] { FullTime(1, Barista), FullTime(2, null), FullTime(3, Server) },
            Existing(3, 0, Morning, Server));

        var result = Assert.Single(plan.Slots);
        Assert.Equal(3, result.Required);
        Assert.Equal(new int?[] { Barista, null }, result.Assigned.Select(a => a.FillsPositionId));
        Assert.Equal(new[] { 1, 2 }, result.Assigned.Select(a => a.UserId));
        Assert.Empty(result.Shortages);
    }

    [Fact]
    public void A_shift_elsewhere_blocks_the_person_without_filling_the_slot()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1) }, new[] { FullTime(1, Barista), FullTime(2, Barista) },
            Existing(1, 0, Morning, Barista, fillsSlot: false));

        Assert.Equal(0, plan.Slots[0].Existing);
        Assert.Equal(2, Assert.Single(plan.Assignments).UserId);
    }

    [Fact]
    public void The_maximum_is_never_exceeded_and_the_conflict_is_counted()
    {
        var slot = Slot(0, Morning, (Barista, 3)) with { MaxStaff = 2 };

        var plan = Plan(new[] { slot }, new[] { FullTime(1, Barista), FullTime(2, Barista), FullTime(3, Barista) },
            Existing(1, 0, Morning, Barista));

        var result = Assert.Single(plan.Slots);
        Assert.Single(result.Assigned);
        Assert.Equal(1, result.OverMax);
        Assert.Empty(result.Shortages);
    }

    [Fact]
    public void Slots_that_need_nobody_are_left_out()
    {
        var plan = Plan(new[] { Slot(0, Morning), Anyone(0, Afternoon, 0) }, new[] { FullTime(1, Barista) });

        Assert.Empty(plan.Slots);
    }

    [Fact]
    public void Work_is_spread_to_whoever_has_fewer_hours()
    {
        var plan = Plan(new[] { Anyone(0, Morning, 1), Anyone(1, Morning, 1), Anyone(2, Morning, 1), Anyone(3, Morning, 1) },
            new[] { FullTime(1, Barista), FullTime(2, Barista) });

        Assert.Equal(new[] { 2, 2 }, plan.Assignments.GroupBy(a => a.UserId).OrderBy(g => g.Key).Select(g => g.Count()));
    }

    [Fact]
    public void An_assigned_person_is_moved_when_that_fills_one_more_place()
    {
        // Lượt đầu người 1 nhận ca sáng (pha chế); ca chiều chỉ người 1 đăng ký được → đổi người 1 xuống chiều, người 2 nhận sáng
        var plan = Plan(new[] { Slot(0, Morning, (Barista, 1)), Anyone(0, Afternoon, 1) },
            new[]
            {
                Registered(FullTime(1, Barista), (0, Morning), (0, Afternoon)),
                Registered(FullTime(2, Barista), (0, Morning))
            });

        Assert.Equal(new[] { (2, 0, Morning.Id), (1, 0, Afternoon.Id) }, Picks(plan));
        Assert.All(plan.Slots, s => Assert.Empty(s.Shortages));
    }

    [Fact]
    public void The_same_input_gives_the_same_plan_whatever_the_order()
    {
        var slots = new[] { Slot(0, Morning, (Barista, 1)), Slot(1, Morning, (Barista, 1)), Anyone(0, Afternoon, 1) };
        var staff = new[] { FullTime(1, Barista), FullTime(2, Barista), FullTime(3, Cashier, Barista) };

        var first = Picks(Plan(slots, staff));
        var second = Picks(Plan(slots.Reverse().ToArray(), staff.Reverse().ToArray()));

        Assert.Equal(first, second);
    }
}
