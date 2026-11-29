using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Features.Organization;
using FW.Application.Features.Scheduling;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Infrastructure.Database;
using FW.Infrastructure.Repositories;
using FW.IntegrationTests.Notifications;

namespace FW.IntegrationTests.Scheduling;

/// <summary>
/// Xem trước tự phân ca (bước 3) trên MySQL thật: gom định biên, lịch rảnh, đơn nghỉ, lịch đã có và cài đặt của một tuần.
/// Đồng hồ giả: Thứ Ba 02/06/2037 10:00, tuần sau bắt đầu 08/06. Mỗi test tạo chi nhánh riêng nên chỉ thấy nhân viên và ca của mình.
/// Seed: chức vụ 4 (thu ngân), 5 (pha chế).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class AutoScheduleServiceTests
{
    private const int Cashier = 4, Barista = 5;

    private readonly DatabaseFixture _db;

    public AutoScheduleServiceTests(DatabaseFixture db)
    {
        _db = db;
    }

    private static readonly DateOnly ThisWeek = new(2037, 6, 1);
    private static readonly DateOnly NextWeek = new(2037, 6, 8);

    private sealed class Clock : IDateTimeProvider
    {
        public DateTime Now { get; set; } = new(2037, 6, 2, 10, 0, 0);
        public DateOnly Today => DateOnly.FromDateTime(Now);
        public DateTime UtcNow => Now.AddHours(-7);
    }

    private sealed class TestUser : ICurrentUserService
    {
        private readonly string _role;

        public TestUser(int userId, int? branchId, string role)
        {
            UserId = userId;
            BranchId = branchId;
            _role = role;
        }

        public int? UserId { get; }
        public int? BranchId { get; }
        public IReadOnlyList<string> Roles => new[] { _role };
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => role == _role;
    }

    private static readonly TestUser Hr = new(4, null, RoleNames.Hr);

    private static TestUser Manager(int branchId) => new(2, branchId, RoleNames.Manager);

    // ------------------------------------------------------------------ dịch vụ

    private static SchedulingSettingsService Settings(DbSession s) => new(new SystemSettingRepository(s), s);

    private static AutoScheduleService Auto(DbSession s, ICurrentUserService user, Clock? clock = null) => new(
        new ScheduleRepository(s), new ShiftRepository(s), new ShiftStaffingRuleRepository(s), new ShiftPositionRequirementRepository(s),
        new BranchRepository(s), new PositionRepository(s), new UserRepository(s), new UserSecondaryPositionRepository(s),
        new AvailabilityRepository(s), new LeaveRequestRepository(s), Settings(s), user, clock ?? new Clock());

    private static ScheduleService Schedules(DbSession s, ICurrentUserService user) => new(
        new ScheduleRepository(s), new ShiftRepository(s), new ShiftStaffingRuleRepository(s), new BranchRepository(s), new UserRepository(s),
        new LeaveRequestRepository(s), new UserSecondaryPositionRepository(s), new RecordingNotifier(), s, user, new Clock());

    // ------------------------------------------------------------------ dữ liệu

    private static Task<int> NewBranchAsync(DbSession s, string status = BranchStatus.Active) =>
        new BranchRepository(s).AddAsync(new Branch
        {
            BranchCode = $"T{Guid.NewGuid():N}"[..10].ToUpperInvariant(), Name = $"Chi nhánh tự phân {Guid.NewGuid():N}"[..28],
            Address = "1 Phố Thử", Latitude = 21.0m, Longitude = 105.8m, Radius = 50, Status = status
        });

    private static async Task<Shift> NewShiftAsync(DbSession s, int branchId, int startHour = 8, int endHour = 12,
        int? maxStaff = null, int? minStaff = null)
    {
        var shift = new Shift
        {
            ShiftCode = $"TP{Guid.NewGuid():N}"[..14], Name = "Ca thử tự phân", BranchId = branchId,
            StartTime = TimeSpan.FromHours(startHour), EndTime = TimeSpan.FromHours(endHour), MaxStaff = maxStaff, MinStaff = minStaff
        };
        await new ShiftRepository(s).AddAsync(shift);
        return shift;
    }

    private static async Task<User> NewEmployeeAsync(DbSession s, int branchId, int positionId = Barista,
        string employment = EmploymentType.FullTime, string status = UserStatus.Active)
    {
        var code = $"T{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var user = new User
        {
            EmployeeCode = code, Email = $"{code.ToLowerInvariant()}@test.flexiwork.vn", PasswordHash = "x",
            FullName = $"Nhân viên {code}", BranchId = branchId, PositionId = positionId, EmploymentType = employment, Status = status
        };
        await new UserRepository(s).AddAsync(user);
        return user;
    }

    private static Task RegisterAsync(DbSession s, User user, DateOnly weekStart, params (int Day, Shift Shift)[] slots) =>
        new AvailabilityService(new AvailabilityRepository(s), new ShiftRepository(s), new UserRepository(s), Settings(s), s,
                new TestUser(user.Id, user.BranchId, RoleNames.Employee), new Clock())
            .SaveMineAsync(new SaveAvailabilityRequest
            {
                WeekStart = weekStart,
                Slots = slots.Select(x => new AvailabilitySlotRequest { Date = weekStart.AddDays(x.Day), ShiftId = x.Shift.Id }).ToList()
            });

    private static Task SecondaryAsync(DbSession s, User user, params int[] positionIds) =>
        new StaffPositionService(new UserRepository(s), new PositionRepository(s), new UserSecondaryPositionRepository(s), s, Hr)
            .SetSecondaryAsync(user.Id, new SecondaryPositionsRequest { PositionIds = positionIds.ToList() });

    private static Task NeedAsync(DbSession s, Shift shift, DateOnly date, params (int Position, int Count)[] positions) =>
        new PositionRequirementService(new ShiftPositionRequirementRepository(s), new ShiftStaffingRuleRepository(s), new ShiftRepository(s),
                new BranchRepository(s), new PositionRepository(s), s, Hr, new Clock())
            .SaveAsync(new SavePositionRequirementRequest
            {
                BranchId = shift.BranchId, ShiftId = shift.Id, Scope = StaffingScopes.Date, Date = date,
                Positions = positions.Select(p => new PositionHeadcountRequest { PositionId = p.Position, Headcount = p.Count }).ToList()
            });

    private static async Task ApprovedLeaveAsync(DbSession s, User user, DateOnly day)
    {
        var type = (await new LeaveTypeRepository(s).GetListAsync(activeOnly: true)).First(t => t.Category == RequestCategory.Leave);
        var date = day.ToDateTime(TimeOnly.MinValue);
        await new LeaveRequestRepository(s).AddAsync(new LeaveRequest
        {
            UserId = user.Id, BranchId = user.BranchId, LeaveTypeId = type.Id, StartDate = date, EndDate = date, DurationDays = 1,
            Reason = "Việc gia đình", Status = RequestStatus.Approved
        });
    }

    private static async Task<Schedule> ScheduleAsync(DbSession s, User user, Shift shift, DateOnly day,
        string status = ScheduleStatus.Scheduled)
    {
        var schedule = new Schedule
        {
            UserId = user.Id, ShiftId = shift.Id, BranchId = user.BranchId!.Value, WorkDate = day.ToDateTime(TimeOnly.MinValue), Status = status
        };
        await new ScheduleRepository(s).AddAsync(schedule);
        return schedule;
    }

    private static AutoSchedulePreviewRequest Preview(DateOnly weekStart, int? branchId = null) =>
        new() { WeekStart = weekStart, BranchId = branchId };

    private static Task<IReadOnlyList<ScheduleDto>> WeekSchedulesAsync(DbSession s, int branchId) =>
        Schedules(s, Hr).GetBranchSchedulesAsync(
            new ScheduleRangeQuery { BranchId = branchId, FromDate = NextWeek, ToDate = NextWeek.AddDays(6) });

    // ------------------------------------------------------------------ kịch bản

    [SkippableFact]
    public async Task Preview_fills_positions_from_availability_leave_and_existing_shifts_without_saving()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var branch = await NewBranchAsync(s);
        var shift = await NewShiftAsync(s, branch);
        var tuesday = NextWeek.AddDays(1);
        await NeedAsync(s, shift, NextWeek, (Barista, 3), (Cashier, 1));
        await NeedAsync(s, shift, tuesday, (Barista, 2), (Cashier, 1));

        var barista = await NewEmployeeAsync(s, branch);
        var onLeave = await NewEmployeeAsync(s, branch);
        var silentPartTime = await NewEmployeeAsync(s, branch, employment: EmploymentType.PartTime);
        var cashier = await NewEmployeeAsync(s, branch, Cashier);
        var both = await NewEmployeeAsync(s, branch, Cashier);
        var suspended = await NewEmployeeAsync(s, branch, status: UserStatus.Suspended);
        await SecondaryAsync(s, both, Barista);
        foreach (var user in new[] { barista, onLeave, cashier, both })
        {
            await RegisterAsync(s, user, NextWeek, (0, shift), (1, shift));
        }
        await ApprovedLeaveAsync(s, onLeave, NextWeek);
        await ScheduleAsync(s, cashier, shift, NextWeek);

        var preview = await Auto(s, Manager(branch)).PreviewAsync(Preview(NextWeek));

        Assert.Equal((branch, NextWeek, NextWeek.AddDays(6)), (preview.BranchId, preview.WeekStart, preview.WeekEnd));
        Assert.Equal(new DateTime(2037, 6, 4, 12, 0, 0), preview.Deadline);
        Assert.False(preview.IsClosed);
        Assert.Contains(preview.Warnings, w => w.Contains("Chưa hết hạn đăng ký"));
        Assert.Contains(preview.Warnings, w => w.Contains("bán thời gian chưa đăng ký") && w.Contains(silentPartTime.FullName));

        var mine = preview.Slots.Where(x => x.ShiftId == shift.Id).ToList();
        Assert.Equal(new[] { NextWeek, tuesday }, mine.Select(x => x.WorkDate));
        var monday = mine[0];
        Assert.Equal((4, 1, 2), (monday.Required, monday.Existing, monday.Proposed));
        var shortage = Assert.Single(monday.Shortages);
        Assert.Equal((Barista, 1), (shortage.PositionId, shortage.Missing));
        Assert.NotNull(shortage.PositionTitle);
        Assert.Contains("1 người nghỉ phép", shortage.Reasons);
        Assert.Contains("1 người bán thời gian chưa đăng ký", shortage.Reasons);
        Assert.Contains("2 người đã ở trong ca này", shortage.Reasons);
        Assert.Equal((3, 0, 3), (mine[1].Required, mine[1].Existing, mine[1].Proposed));
        Assert.Equal((7, 5, 1), (preview.RequiredCount, preview.ProposedCount, preview.MissingCount));

        var mondayPicks = preview.Assignments.Where(a => a.WorkDate == NextWeek).ToList();
        Assert.Equal(new[] { barista.Id, both.Id }.OrderBy(x => x), mondayPicks.Select(a => a.UserId).OrderBy(x => x));
        var secondary = mondayPicks.Single(a => a.UserId == both.Id);
        Assert.Equal((Barista, true), (secondary.PositionId, secondary.IsSecondary));
        Assert.Null(mondayPicks.Single(a => a.UserId == barista.Id).PositionId);
        Assert.DoesNotContain(preview.Assignments, a => a.UserId == silentPartTime.Id || a.UserId == suspended.Id);
        Assert.DoesNotContain(preview.Employees, e => e.UserId == suspended.Id);
        var summary = preview.Employees.Single(e => e.UserId == cashier.Id);
        Assert.Equal((true, 1, 1, 8m), (summary.Registered, summary.ExistingShifts, summary.ProposedShifts, summary.TotalHours));

        Assert.Single(await WeekSchedulesAsync(s, branch)); // xem trước không ghi gì

        // Lưu đề xuất qua API xếp lịch sẵn có: mọi dòng đều hợp lệ, xem trước lại không đề xuất thêm
        var created = await Schedules(s, Manager(branch)).CreateAsync(new CreateSchedulesRequest
        {
            Items = preview.Assignments.Select(a => new ScheduleItemRequest
            {
                UserId = a.UserId, ShiftId = a.ShiftId, WorkDate = a.WorkDate, PositionId = a.PositionId
            }).ToList()
        });
        Assert.Equal(5, created.Created);
        var again = await Auto(s, Manager(branch)).PreviewAsync(Preview(NextWeek));
        Assert.Empty(again.Assignments);
        Assert.Equal(1, again.MissingCount);
        Assert.Equal(6, again.Slots.Where(x => x.ShiftId == shift.Id).Sum(x => x.Existing));
    }

    [SkippableFact]
    public async Task Preview_checks_rest_around_the_week_and_ignores_cancelled_shifts()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var branch = await NewBranchAsync(s);
        var morning = await NewShiftAsync(s, branch);
        var night = await NewShiftAsync(s, branch, startHour: 22, endHour: 6);
        await NeedAsync(s, morning, NextWeek, (Barista, 2));
        var tired = await NewEmployeeAsync(s, branch);
        var rested = await NewEmployeeAsync(s, branch);
        await ScheduleAsync(s, tired, night, NextWeek.AddDays(-1));                        // tan ca 06:00 thứ Hai
        await ScheduleAsync(s, rested, night, NextWeek, ScheduleStatus.Cancelled);

        var preview = await Auto(s, Manager(branch)).PreviewAsync(Preview(NextWeek));

        var slot = preview.Slots.Single(x => x.ShiftId == morning.Id);
        Assert.Equal((2, 0, 1), (slot.Required, slot.Existing, slot.Proposed));
        Assert.Equal(rested.Id, Assert.Single(preview.Assignments, a => a.ShiftId == morning.Id).UserId);
        Assert.Contains("1 người không đủ giờ nghỉ giữa hai ca", Assert.Single(slot.Shortages).Reasons);
        Assert.Equal(0, preview.Employees.Single(e => e.UserId == tired.Id).ExistingShifts); // ca Chủ nhật tuần trước không tính vào tuần
    }

    [SkippableFact]
    public async Task Preview_skips_shifts_already_started_and_warns_about_conflicting_limits()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var branch = await NewBranchAsync(s);
        var daily = await NewShiftAsync(s, branch, minStaff: 1);
        var evening = await NewShiftAsync(s, branch, startHour: 17, endHour: 22);
        var friday = ThisWeek.AddDays(4);
        await NeedAsync(s, evening, friday, (Barista, 3));
        await new ShiftStaffingService(new ShiftStaffingRuleRepository(s), new ShiftPositionRequirementRepository(s), new PositionRepository(s),
                new ShiftRepository(s), new BranchRepository(s), Hr, new Clock())
            .SaveAsync(new StaffingRuleRequest
            {
                BranchId = branch, ShiftId = evening.Id, Scope = StaffingScopes.Date, Date = friday, MaxStaff = 1
            });
        var only = await NewEmployeeAsync(s, branch);

        var preview = await Auto(s, Hr).PreviewAsync(Preview(ThisWeek, branch));

        Assert.True(preview.IsClosed);
        Assert.DoesNotContain(preview.Warnings, w => w.Contains("Chưa hết hạn đăng ký"));
        // Đang là 10:00 Thứ Ba: ca 08:00 của Thứ Hai và Thứ Ba đã bắt đầu
        Assert.Equal(Enumerable.Range(2, 5).Select(d => ThisWeek.AddDays(d)),
            preview.Slots.Where(x => x.ShiftId == daily.Id).Select(x => x.WorkDate));
        Assert.All(preview.Assignments, a => Assert.False(a.Registered));
        Assert.Equal(5, preview.Assignments.Count(a => a.UserId == only.Id)); // mỗi ngày một ca
        Assert.Contains(preview.Warnings, w => w.Contains("toàn thời gian chưa đăng ký") && w.Contains(only.FullName));
        Assert.Contains(preview.Warnings, w => w.Contains(evening.ShiftCode) && w.Contains("số tối đa 1"));
    }

    [SkippableFact]
    public async Task Preview_validates_the_week_and_the_branch()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var branch = await NewBranchAsync(s);
        var other = await NewBranchAsync(s);
        var closed = await NewBranchAsync(s, BranchStatus.Inactive);
        var manager = Auto(s, Manager(branch));
        Task Rejected(AutoSchedulePreviewRequest request) => Assert.ThrowsAsync<BadRequestException>(() => manager.PreviewAsync(request));

        await Rejected(Preview(default));
        await Rejected(Preview(NextWeek.AddDays(1)));       // không phải Thứ Hai
        await Rejected(Preview(ThisWeek.AddDays(-7)));      // tuần đã qua
        await Rejected(Preview(NextWeek.AddDays(371)));     // quá xa
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.PreviewAsync(Preview(NextWeek, other)));
        await Assert.ThrowsAsync<BadRequestException>(() => Auto(s, Hr).PreviewAsync(Preview(NextWeek)));
        await Assert.ThrowsAsync<BadRequestException>(() => Auto(s, Hr).PreviewAsync(Preview(NextWeek, closed)));
        await Assert.ThrowsAsync<NotFoundException>(() => Auto(s, Hr).PreviewAsync(Preview(NextWeek, 999_999)));

        // Chi nhánh chưa có ai: vẫn trả kết quả rỗng thay vì lỗi
        var empty = await Auto(s, Hr).PreviewAsync(Preview(NextWeek, other));
        Assert.Empty(empty.Assignments);
        Assert.Empty(empty.Employees);
    }
}
