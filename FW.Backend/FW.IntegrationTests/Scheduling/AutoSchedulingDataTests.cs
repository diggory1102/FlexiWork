using FW.Application.Common.Exceptions;
using FW.Application.Common.Interfaces;
using FW.Application.Features.Organization;
using FW.Application.Features.Requests;
using FW.Application.Features.Scheduling;
using FW.Application.Features.ShiftTasks;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Domain.Services;
using FW.Infrastructure.Database;
using FW.Infrastructure.Repositories;
using FW.IntegrationTests.Notifications;
using Microsoft.Extensions.Logging.Abstractions;

namespace FW.IntegrationTests.Scheduling;

/// <summary>
/// Dữ liệu cho tự phân ca (bước 1) trên MySQL thật: đăng ký lịch rảnh theo tuần và hạn đăng ký, định biên theo vị trí,
/// chức vụ kiêm nhiệm, vị trí trên từng ca (xếp, sao chép, đổi ca, checklist) và cài đặt xếp lịch.
/// Đồng hồ giả: Thứ Ba 02/06/2037 10:00, nên tuần sau bắt đầu 08/06 và hết hạn đăng ký 12:00 Thứ Năm 04/06.
/// Mỗi test tạo ca, nhân viên và chức vụ riêng. Seed: người dùng 2 = Quản lý chi nhánh 1, 4 = HR; chức vụ 4, 5.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class AutoSchedulingDataTests
{
    private const int Branch1 = 1, Branch2 = 2, Cashier = 4, Barista = 5;

    private readonly DatabaseFixture _db;

    public AutoSchedulingDataTests(DatabaseFixture db)
    {
        _db = db;
    }

    private static readonly DateOnly NextWeek = new(2037, 6, 8);

    private sealed class Clock : IDateTimeProvider
    {
        public DateTime Now { get; set; } = new(2037, 6, 2, 10, 0, 0);
        public DateOnly Today => DateOnly.FromDateTime(Now);
        public DateTime UtcNow => Now.AddHours(-7);
    }

    private sealed class TestUser : ICurrentUserService
    {
        private readonly string[] _roles;

        public TestUser(int userId, int? branchId, params string[] roles)
        {
            UserId = userId;
            BranchId = branchId;
            _roles = roles.Length == 0 ? new[] { RoleNames.Employee } : roles;
        }

        public int? UserId { get; }
        public int? BranchId { get; }
        public IReadOnlyList<string> Roles => _roles;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => _roles.Contains(role);
    }

    private sealed class NoStorage : IFileStorageService
    {
        public Task<FileUploadResult> UploadImageAsync(Stream content, string fileName, string folder, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(string publicId, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private static readonly TestUser Manager1 = new(2, Branch1, RoleNames.Manager);
    private static readonly TestUser Hr = new(4, null, RoleNames.Hr);

    private static TestUser Self(User u) => new(u.Id, u.BranchId);

    // ------------------------------------------------------------------ dịch vụ

    private static SchedulingSettingsService Settings(DbSession s) => new(new SystemSettingRepository(s), s);

    private static AvailabilityService Availability(DbSession s, ICurrentUserService user, Clock? clock = null) => new(
        new AvailabilityRepository(s), new ShiftRepository(s), new UserRepository(s), Settings(s), s, user, clock ?? new Clock());

    private static PositionRequirementService Requirements(DbSession s, ICurrentUserService user) => new(
        new ShiftPositionRequirementRepository(s), new ShiftStaffingRuleRepository(s), new ShiftRepository(s), new BranchRepository(s),
        new PositionRepository(s), s, user, new Clock());

    private static ShiftStaffingService Staffing(DbSession s, ICurrentUserService user) => new(
        new ShiftStaffingRuleRepository(s), new ShiftPositionRequirementRepository(s), new PositionRepository(s), new ShiftRepository(s),
        new BranchRepository(s), user, new Clock());

    private static StaffPositionService StaffPositions(DbSession s, ICurrentUserService user) => new(
        new UserRepository(s), new PositionRepository(s), new UserSecondaryPositionRepository(s), s, user);

    private static ScheduleService Schedules(DbSession s, ICurrentUserService user, RecordingNotifier? notes = null) => new(
        new ScheduleRepository(s), new ShiftRepository(s), new ShiftStaffingRuleRepository(s), new BranchRepository(s), new UserRepository(s),
        new LeaveRequestRepository(s), new UserSecondaryPositionRepository(s), notes ?? new RecordingNotifier(), s, user, new Clock());

    private static ShiftTaskService Tasks(DbSession s, ICurrentUserService user) => new(
        new ShiftTaskRepository(s), new ShiftTaskAssignmentRepository(s), new ShiftRepository(s), new ScheduleRepository(s),
        new UserRepository(s), new PositionRepository(s), new BranchRepository(s), new NoStorage(), user, new Clock(),
        NullLogger<ShiftTaskService>.Instance);

    private static RequestScheduleChecker Checker(DbSession s) => new(
        new ScheduleRepository(s), new ShiftRepository(s), new UserRepository(s), new LeaveRequestRepository(s),
        new UserSecondaryPositionRepository(s), new Clock());

    // ------------------------------------------------------------------ dữ liệu

    private static async Task<Shift> NewShiftAsync(DbSession s, int? branchId = Branch1, int startHour = 8, int endHour = 12,
        int? maxStaff = null, int? minStaff = null)
    {
        var shift = new Shift
        {
            ShiftCode = $"AS{Guid.NewGuid():N}"[..14], Name = "Ca tự phân", BranchId = branchId,
            StartTime = TimeSpan.FromHours(startHour), EndTime = TimeSpan.FromHours(endHour), MaxStaff = maxStaff, MinStaff = minStaff
        };
        await new ShiftRepository(s).AddAsync(shift);
        return shift;
    }

    private static async Task<User> NewEmployeeAsync(DbSession s, int? branchId = Branch1, int? positionId = Cashier,
        string status = UserStatus.Active)
    {
        var code = $"A{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var user = new User
        {
            EmployeeCode = code, Email = $"{code.ToLowerInvariant()}@test.flexiwork.vn", PasswordHash = "x",
            FullName = $"Nhân viên {code}", BranchId = branchId, PositionId = positionId, Status = status
        };
        await new UserRepository(s).AddAsync(user);
        return user;
    }

    private static async Task<Position> NewPositionAsync(DbSession s)
    {
        var position = new Position { Title = $"Vị trí {Guid.NewGuid():N}"[..20], BaseSalaryPerHour = 25000 };
        await new PositionRepository(s).AddAsync(position);
        return position;
    }

    private static Task SecondaryAsync(DbSession s, User user, params int[] positionIds) =>
        StaffPositions(s, Hr).SetSecondaryAsync(user.Id, new SecondaryPositionsRequest { PositionIds = positionIds.ToList() });

    private static SaveAvailabilityRequest Week(DateOnly weekStart, params (int Day, Shift Shift)[] slots) => new()
    {
        WeekStart = weekStart,
        Slots = slots.Select(x => new AvailabilitySlotRequest { Date = weekStart.AddDays(x.Day), ShiftId = x.Shift.Id }).ToList()
    };

    private static SavePositionRequirementRequest Need(Shift shift, string scope, params (int Position, int Count)[] positions) => new()
    {
        ShiftId = shift.Id, Scope = scope, Positions = positions.Select(p => new PositionHeadcountRequest { PositionId = p.Position, Headcount = p.Count }).ToList()
    };

    private static CreateSchedulesRequest One(User user, Shift shift, DateOnly day, int? positionId = null) => new()
    {
        Items = new List<ScheduleItemRequest> { new() { UserId = user.Id, ShiftId = shift.Id, WorkDate = day, PositionId = positionId } }
    };

    private static async Task<ScheduleDto> SingleScheduleAsync(DbSession s, User user, DateOnly day) =>
        Assert.Single(await Schedules(s, Hr).GetBranchSchedulesAsync(
            new ScheduleRangeQuery { BranchId = Branch1, FromDate = day, ToDate = day, UserId = user.Id }));

    // ------------------------------------------------------------------ lịch rảnh

    [SkippableFact]
    public async Task Availability_tells_busy_all_week_apart_from_not_registered()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var morning = await NewShiftAsync(s);
        var evening = await NewShiftAsync(s, startHour: 17, endHour: 22);
        var registered = await NewEmployeeAsync(s);
        var silent = await NewEmployeeAsync(s);
        var suspended = await NewEmployeeAsync(s, status: UserStatus.Suspended);
        var elsewhere = await NewEmployeeAsync(s, Branch2);
        var mine = Availability(s, Self(registered));

        var empty = await mine.GetMineAsync(null);
        Assert.Equal((NextWeek, NextWeek.AddDays(6)), (empty.WeekStart, empty.WeekEnd));
        Assert.Equal(new DateTime(2037, 6, 4, 12, 0, 0), empty.Deadline);
        Assert.True(empty.CanEdit);
        Assert.False(empty.Submitted);
        Assert.Contains(empty.Shifts, x => x.Id == morning.Id && x.StartTime == "08:00");

        // Ô chọn trùng chỉ lưu một lần
        var saved = await mine.SaveMineAsync(Week(NextWeek, (0, morning), (0, morning), (5, evening)));
        Assert.True(saved.Submitted);
        Assert.Equal(new[] { new AvailabilitySlotDto(NextWeek, morning.Id), new AvailabilitySlotDto(NextWeek.AddDays(5), evening.Id) }, saved.Slots);

        // Lưu lại thay toàn bộ; không chọn ca nào = bận cả tuần nhưng vẫn là đã đăng ký
        await mine.SaveMineAsync(Week(NextWeek, (1, evening)));
        Assert.Equal(new AvailabilitySlotDto(NextWeek.AddDays(1), evening.Id), Assert.Single((await mine.GetMineAsync(NextWeek)).Slots));
        var busy = await mine.SaveMineAsync(Week(NextWeek));
        Assert.True(busy.Submitted);
        Assert.Empty(busy.Slots);

        var branch = await Availability(s, Manager1).GetBranchAsync(null, null);
        Assert.Equal(NextWeek, branch.WeekStart);
        Assert.False(branch.IsClosed);
        var a = branch.Employees.Single(e => e.UserId == registered.Id);
        var b = branch.Employees.Single(e => e.UserId == silent.Id);
        Assert.True(a.Submitted);
        Assert.Empty(a.Slots);
        Assert.False(b.Submitted);
        Assert.Null(b.SubmittedAt);
        Assert.DoesNotContain(branch.Employees, e => e.UserId == suspended.Id || e.UserId == elsewhere.Id);
        Assert.Equal(branch.Employees.Count(e => e.Submitted), branch.SubmittedCount);
    }

    [SkippableFact]
    public async Task Availability_locks_at_the_deadline_which_follows_the_settings()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var employee = await NewEmployeeAsync(s);
        var clock = new Clock();
        var mine = Availability(s, Self(employee), clock);
        await mine.SaveMineAsync(Week(NextWeek, (2, shift)));

        clock.Now = new DateTime(2037, 6, 4, 12, 0, 0);
        var error = await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek)));
        Assert.Contains("hết hạn đăng ký", error.Message);
        var locked = await mine.GetMineAsync(NextWeek);
        Assert.False(locked.CanEdit);
        Assert.NotNull(locked.LockedReason);
        Assert.Single(locked.Slots); // vẫn xem được bản đã nộp
        Assert.Equal(NextWeek.AddDays(7), (await mine.GetMineAsync(null)).WeekStart);
        Assert.True((await Availability(s, Manager1, clock).GetBranchAsync(null, NextWeek)).IsClosed);

        try
        {
            // Dời hạn sang 18:00 Thứ Sáu → tuần đó mở lại
            await Settings(s).UpdateAsync(new SchedulingSettingsRequest
            {
                AvailabilityDeadlineDay = 5, AvailabilityDeadlineTime = "18:00", MaxShiftsPerDay = 1, PartTimeMaxWeeklyHours = 40, MinRestHours = 8
            });
            Assert.True((await mine.SaveMineAsync(Week(NextWeek))).CanEdit);
        }
        finally
        {
            await RestoreSettingsAsync(s);
        }
    }

    [SkippableFact]
    public async Task Availability_rejects_wrong_weeks_dates_shifts_and_other_branches()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var otherBranch = await NewShiftAsync(s, Branch2);
        var employee = await NewEmployeeAsync(s);
        var homeless = await NewEmployeeAsync(s, branchId: null);
        var mine = Availability(s, Self(employee));

        await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek.AddDays(1))));   // không phải Thứ Hai
        await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek.AddDays(-7))));  // tuần đang diễn ra
        await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek.AddDays(28))));  // quá 4 tuần
        await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek, (7, shift))));  // ngày ngoài tuần
        await Assert.ThrowsAsync<BadRequestException>(() => mine.SaveMineAsync(Week(NextWeek, (0, otherBranch))));
        await Assert.ThrowsAsync<BadRequestException>(() => mine.GetMineAsync(NextWeek.AddDays(2)));
        Assert.False((await mine.GetMineAsync(NextWeek)).Submitted); // lần lưu lỗi không để lại gì

        var none = Availability(s, Self(homeless));
        Assert.False((await none.GetMineAsync(null)).CanEdit);
        await Assert.ThrowsAsync<BadRequestException>(() => none.SaveMineAsync(Week(NextWeek)));

        await Assert.ThrowsAsync<ForbiddenException>(() => Availability(s, Manager1).GetBranchAsync(Branch2, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => mine.GetBranchAsync(null, null));
        await Assert.ThrowsAsync<BadRequestException>(() => Availability(s, Hr).GetBranchAsync(null, null));
        Assert.Equal(Branch2, (await Availability(s, Hr).GetBranchAsync(Branch2, null)).BranchId);
    }

    // ------------------------------------------------------------------ định biên theo vị trí

    [SkippableFact]
    public async Task Position_requirements_are_resolved_by_date_then_weekday_then_default()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var service = Requirements(s, Manager1);
        var shift = await NewShiftAsync(s, minStaff: 4, maxStaff: 8);
        var saturday = NextWeek.AddDays(5);

        var saved = await service.SaveAsync(Need(shift, StaffingScopes.Default, (Barista, 2), (Cashier, 1)));
        Assert.Equal(("default", 3), (saved.Scope, saved.Total));
        var weekday = Need(shift, StaffingScopes.Weekday, (Barista, 3), (Cashier, 2));
        weekday.DayOfWeek = 6;
        await service.SaveAsync(weekday);
        var date = Need(shift, StaffingScopes.Date, (Barista, 0), (Cashier, 1));
        date.Date = NextWeek.AddDays(12); // thứ Bảy tuần kế tiếp
        await service.SaveAsync(date);

        var listed = (await service.GetAsync(null)).Where(r => r.ShiftId == shift.Id).ToList();
        Assert.Equal(new[] { "default", "weekday", "date" }, listed.Select(r => r.Scope));

        var effective = (await Staffing(s, Manager1).GetEffectiveAsync(null, NextWeek, NextWeek.AddDays(13)))
            .Where(e => e.ShiftId == shift.Id).ToDictionary(e => e.Date);
        var monday = effective[NextWeek];
        Assert.Equal((4, 8), (monday.MinStaff, monday.MaxStaff)); // tối thiểu chung 4 > tổng theo vị trí 3
        Assert.Equal(new[] { (Cashier, 1), (Barista, 2) }, monday.Positions.Select(p => (p.PositionId, p.Headcount)));
        Assert.Equal(5, effective[saturday].MinStaff);            // tổng theo thứ Bảy 5 > 4
        Assert.Equal((Cashier, 1), Assert.Single(effective[NextWeek.AddDays(12)].Positions.Select(p => (p.PositionId, p.Headcount))));

        // Lưu lại thay toàn bộ bộ cũ; bỏ ngoại lệ thì quay về bộ chung hơn
        await service.SaveAsync(Need(shift, StaffingScopes.Default, (Cashier, 6)));
        Assert.Equal(6, (await service.GetAsync(null)).Single(r => r.ShiftId == shift.Id && r.Scope == "default").Total);
        await service.DeleteAsync(new PositionRequirementKey { ShiftId = shift.Id, Scope = StaffingScopes.Weekday, DayOfWeek = 6 });
        var after = (await Staffing(s, Manager1).GetEffectiveAsync(null, saturday, saturday)).Single(e => e.ShiftId == shift.Id);
        Assert.Equal((6, 6), (after.MinStaff, Assert.Single(after.Positions).Headcount));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.DeleteAsync(new PositionRequirementKey { ShiftId = shift.Id, Scope = StaffingScopes.Weekday, DayOfWeek = 6 }));
    }

    [SkippableFact]
    public async Task A_shift_without_general_limits_shows_up_when_it_has_position_requirements()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        await Requirements(s, Manager1).SaveAsync(Need(shift, StaffingScopes.Default, (Barista, 2)));

        var cell = (await Staffing(s, Manager1).GetEffectiveAsync(null, NextWeek, NextWeek)).Single(e => e.ShiftId == shift.Id);

        Assert.Equal((2, null), (cell.MinStaff, cell.MaxStaff));
    }

    [SkippableFact]
    public async Task Position_requirements_validate_totals_positions_scope_and_branch()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var service = Requirements(s, Manager1);
        var shift = await NewShiftAsync(s, maxStaff: 3);
        var otherBranch = await NewShiftAsync(s, Branch2);
        Task Rejected(SavePositionRequirementRequest request) => Assert.ThrowsAsync<BadRequestException>(() => service.SaveAsync(request));

        var over = await Assert.ThrowsAsync<BadRequestException>(() => service.SaveAsync(Need(shift, StaffingScopes.Default, (Barista, 3), (Cashier, 1))));
        Assert.Contains("vượt số tối đa 3", over.Message);
        await Rejected(Need(shift, StaffingScopes.Default, (Barista, 1), (Barista, 1)));
        await Rejected(Need(shift, StaffingScopes.Default, (999_999, 1)));
        await Rejected(Need(shift, StaffingScopes.Default, (Barista, -1)));
        await Rejected(Need(shift, StaffingScopes.Default));
        await Rejected(Need(shift, "month", (Barista, 1)));
        await Rejected(Need(shift, StaffingScopes.Weekday, (Barista, 1)));                       // thiếu thứ
        await Rejected(Need(otherBranch, StaffingScopes.Default, (Barista, 1)));
        var past = Need(shift, StaffingScopes.Date, (Barista, 1));
        past.Date = new Clock().Today.AddDays(-1);
        await Rejected(past);

        // Ngoại lệ định biên của đúng ngày nới số tối đa → được khai báo nhiều hơn mặc định cho ngày đó
        var party = NextWeek.AddDays(3);
        await Staffing(s, Manager1).SaveAsync(new StaffingRuleRequest { ShiftId = shift.Id, Scope = StaffingScopes.Date, Date = party, MaxStaff = 6 });
        var bigger = Need(shift, StaffingScopes.Date, (Barista, 5));
        bigger.Date = party;
        Assert.Equal(5, (await service.SaveAsync(bigger)).Total);

        var foreign = Need(otherBranch, StaffingScopes.Default, (Barista, 1));
        foreign.BranchId = Branch2;
        await Assert.ThrowsAsync<ForbiddenException>(() => service.SaveAsync(foreign));
        Assert.Equal(1, (await Requirements(s, Hr).SaveAsync(foreign)).Total);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetAsync(Branch2));
    }

    [SkippableFact]
    public async Task A_position_required_by_a_shift_cannot_be_deleted()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var position = await NewPositionAsync(s);
        var employee = await NewEmployeeAsync(s);
        var positions = new PositionService(new PositionRepository(s), new UserRepository(s), new Clock());
        await Requirements(s, Manager1).SaveAsync(Need(shift, StaffingScopes.Default, (position.Id, 1)));
        await SecondaryAsync(s, employee, position.Id, Barista);

        var error = await Assert.ThrowsAsync<BadRequestException>(() => positions.DeleteAsync(position.Id));
        Assert.Contains("định biên theo vị trí", error.Message);

        await Requirements(s, Manager1).DeleteAsync(new PositionRequirementKey { ShiftId = shift.Id, Scope = StaffingScopes.Default });
        await positions.DeleteAsync(position.Id);

        // Chức vụ đã xóa biến khỏi danh sách kiêm nhiệm
        var staff = (await StaffPositions(s, Manager1).GetBranchAsync(null)).Single(p => p.UserId == employee.Id);
        Assert.Equal(Barista, Assert.Single(staff.Secondary).Id);
    }

    // ------------------------------------------------------------------ chức vụ kiêm nhiệm

    [SkippableFact]
    public async Task Secondary_positions_are_managed_within_the_branch()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var employee = await NewEmployeeAsync(s);
        var elsewhere = await NewEmployeeAsync(s, Branch2);
        var service = StaffPositions(s, Manager1);
        SecondaryPositionsRequest Ids(params int[] ids) => new() { PositionIds = ids.ToList() };

        var saved = await service.SetSecondaryAsync(employee.Id, Ids(Barista, Barista));
        Assert.Equal(Cashier, saved.Primary!.Id);
        Assert.Equal(Barista, Assert.Single(saved.Secondary).Id);

        await Assert.ThrowsAsync<BadRequestException>(() => service.SetSecondaryAsync(employee.Id, Ids(Cashier)));  // trùng chức vụ chính
        await Assert.ThrowsAsync<BadRequestException>(() => service.SetSecondaryAsync(employee.Id, Ids(999_999)));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.SetSecondaryAsync(elsewhere.Id, Ids(Barista)));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetBranchAsync(Branch2));
        await Assert.ThrowsAsync<NotFoundException>(() => service.SetSecondaryAsync(999_999, Ids(Barista)));
        Assert.Single((await StaffPositions(s, Hr).SetSecondaryAsync(elsewhere.Id, Ids(Barista))).Secondary);

        Assert.Empty((await service.SetSecondaryAsync(employee.Id, Ids())).Secondary);
        Assert.Empty((await service.GetBranchAsync(null)).Single(p => p.UserId == employee.Id).Secondary);
    }

    // ------------------------------------------------------------------ vị trí trên ca

    [SkippableFact]
    public async Task A_schedule_only_takes_a_position_the_person_can_stand()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var employee = await NewEmployeeAsync(s);
        var notes = new RecordingNotifier();
        var manager = Schedules(s, Manager1, notes);
        var day = NextWeek;

        var refused = await Assert.ThrowsAsync<BadRequestException>(() => manager.CreateAsync(One(employee, shift, day, Barista)));
        Assert.Contains("không đảm nhiệm vị trí", Assert.Single(refused.Errors!));

        await manager.CreateAsync(One(employee, shift, day));
        var byPrimary = await SingleScheduleAsync(s, employee, day);
        Assert.Equal(Cashier, byPrimary.PositionId); // không ghi vị trí = chức vụ chính
        Assert.NotNull(byPrimary.PositionTitle);
        await Assert.ThrowsAsync<BadRequestException>(() => manager.SetPositionAsync(byPrimary.Id, new SchedulePositionRequest { PositionId = Barista }));

        await SecondaryAsync(s, employee, Barista);
        await manager.SetPositionAsync(byPrimary.Id, new SchedulePositionRequest { PositionId = Barista });
        Assert.Equal(Barista, (await SingleScheduleAsync(s, employee, day)).PositionId);
        Assert.Empty(notes.Items); // lịch nháp: không báo

        await manager.PublishAsync(new ScheduleRangeRequest { FromDate = day, ToDate = day });
        notes.Items.Clear();
        await manager.SetPositionAsync(byPrimary.Id, new SchedulePositionRequest());
        Assert.Equal(Cashier, (await SingleScheduleAsync(s, employee, day)).PositionId);
        Assert.Equal("Vị trí trong ca thay đổi", Assert.Single(notes.Items).Title);
        await manager.SetPositionAsync(byPrimary.Id, new SchedulePositionRequest()); // không đổi gì → không báo thêm
        Assert.Single(notes.Items);

        var otherBranchManager = new TestUser(2, Branch2, RoleNames.Manager);
        await Assert.ThrowsAsync<ForbiddenException>(() => Schedules(s, otherBranchManager).SetPositionAsync(byPrimary.Id, new SchedulePositionRequest()));
        var row = (await new ScheduleRepository(s).GetByIdAsync(byPrimary.Id))!;
        row.Status = ScheduleStatus.InProgress;
        await new ScheduleRepository(s).UpdateAsync(row);
        await Assert.ThrowsAsync<BadRequestException>(() => manager.SetPositionAsync(byPrimary.Id, new SchedulePositionRequest { PositionId = Barista }));
    }

    [SkippableFact]
    public async Task Copying_keeps_the_position_only_while_the_person_still_qualifies()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var keeps = await NewEmployeeAsync(s);
        var loses = await NewEmployeeAsync(s);
        await SecondaryAsync(s, keeps, Barista);
        await SecondaryAsync(s, loses, Barista);
        var manager = Schedules(s, Manager1);
        var source = NextWeek.AddDays(70);
        var target = source.AddDays(7);
        await manager.CreateAsync(One(keeps, shift, source, Barista));
        await manager.CreateAsync(One(loses, shift, source, Barista));
        await SecondaryAsync(s, loses);

        await manager.CopyAsync(new CopySchedulesRequest { SourceFrom = source, TargetFrom = target, Days = 1 });

        Assert.Equal(Barista, (await SingleScheduleAsync(s, keeps, target)).PositionId);
        Assert.Equal(Cashier, (await SingleScheduleAsync(s, loses, target)).PositionId);
    }

    [SkippableFact]
    public async Task Swapping_shifts_keeps_the_position_when_the_colleague_can_stand_it()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var owner = await NewEmployeeAsync(s);
        var qualified = await NewEmployeeAsync(s);
        var unqualified = await NewEmployeeAsync(s);
        await SecondaryAsync(s, owner, Barista);
        await SecondaryAsync(s, qualified, Barista);
        var day = NextWeek.AddDays(1);
        await Schedules(s, Manager1).CreateAsync(One(owner, shift, day, Barista));
        var repository = new ScheduleRepository(s);
        var source = (await repository.GetByIdAsync((await SingleScheduleAsync(s, owner, day)).Id))!;

        async Task<int?> PositionAfterGivingTo(User colleague)
        {
            var plan = new SwapPlan(new FW.Application.Features.Requests.ScheduledShift(source, shift), null, colleague);
            return (await Checker(s).ResolveSwapPositionsAsync(plan)).Source;
        }

        Assert.Equal(Barista, await PositionAfterGivingTo(qualified));
        Assert.Null(await PositionAfterGivingTo(unqualified));

        Assert.True(await repository.TryReassignAsync(source.Id, owner.Id, qualified.Id, Barista));
        Assert.Equal(Barista, (await repository.GetByIdAsync(source.Id))!.PositionId);
        Assert.True(await repository.TryReassignAsync(source.Id, qualified.Id, unqualified.Id, null));
        Assert.Equal(Cashier, (await SingleScheduleAsync(s, unqualified, day)).PositionId);
    }

    [SkippableFact]
    public async Task The_checklist_follows_the_position_of_the_shift()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var shift = await NewShiftAsync(s);
        var employee = await NewEmployeeAsync(s);
        await SecondaryAsync(s, employee, Barista);
        var templates = Tasks(s, new TestUser(2, Branch1, RoleNames.Manager));
        ShiftTaskTemplateRequest Task_(string title, int? position) => new()
        {
            ShiftId = shift.Id, BranchId = Branch1, PositionId = position, Title = title, Phase = TaskPhase.During,
            IsMandatory = true, AssignMode = TaskAssignMode.Each
        };
        await templates.CreateTemplateAsync(Task_("Đếm tiền quầy", Cashier));
        await templates.CreateTemplateAsync(Task_("Vệ sinh máy pha", Barista));
        await templates.CreateTemplateAsync(Task_("Mặc đồng phục", null));
        var day = new Clock().Today;
        await Schedules(s, Manager1).CreateAsync(One(employee, shift, day, Barista));
        await Schedules(s, Manager1).PublishAsync(new ScheduleRangeRequest { FromDate = day, ToDate = day });
        var id = (await SingleScheduleAsync(s, employee, day)).Id;
        var expected = new[] { "Mặc đồng phục", "Vệ sinh máy pha" };

        var preview = await Tasks(s, Self(employee)).GetScheduleTasksAsync(id);
        Assert.Equal(expected, preview.Tasks.Select(t => t.Title).OrderBy(t => t));

        var row = (await new ScheduleRepository(s).GetByIdAsync(id))!;
        row.Status = ScheduleStatus.InProgress;
        await new ScheduleRepository(s).UpdateAsync(row);
        var progress = await Tasks(s, Manager1).GetProgressAsync(new TaskProgressFilter { Date = day });

        var assigned = await Tasks(s, Self(employee)).GetScheduleTasksAsync(id);
        Assert.Equal(expected, assigned.Tasks.Select(t => t.Title).OrderBy(t => t));
        Assert.Equal(2, progress.Schedules.Single(p => p.ScheduleId == id).Total);
    }

    // ------------------------------------------------------------------ cài đặt

    [SkippableFact]
    public async Task Scheduling_settings_default_update_and_ignore_bad_stored_values()
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var s = _db.CreateSession();
        var service = Settings(s);
        try
        {
            Assert.Equal(SchedulingSettings.Default, await service.GetAsync()); // dữ liệu mẫu = mặc định

            var updated = await service.UpdateAsync(new SchedulingSettingsRequest
            {
                AvailabilityDeadlineDay = 3, AvailabilityDeadlineTime = "17:30", MaxShiftsPerDay = 2, PartTimeMaxWeeklyHours = 30, MinRestHours = 0
            });
            Assert.Equal(new SchedulingSettings(3, new TimeSpan(17, 30, 0), 2, 30, 0), updated);

            await Assert.ThrowsAsync<BadRequestException>(() => service.UpdateAsync(new SchedulingSettingsRequest
            {
                AvailabilityDeadlineDay = 8, AvailabilityDeadlineTime = "17:30", MaxShiftsPerDay = 2, PartTimeMaxWeeklyHours = 30, MinRestHours = 8
            }));
            await Assert.ThrowsAsync<BadRequestException>(() => service.UpdateAsync(new SchedulingSettingsRequest
            {
                AvailabilityDeadlineDay = 3, AvailabilityDeadlineTime = "25:00", MaxShiftsPerDay = 2, PartTimeMaxWeeklyHours = 30, MinRestHours = 8
            }));

            var settings = new SystemSettingRepository(s);
            await settings.SetValueAsync(SystemSettingKeys.MinRestHours, "99");
            await settings.SetValueAsync(SystemSettingKeys.AvailabilityDeadlineTime, "trưa");
            var read = await service.GetAsync();
            Assert.Equal((8, TimeSpan.FromHours(12), 3), (read.MinRestHours, read.AvailabilityDeadlineTime, read.AvailabilityDeadlineDay));
        }
        finally
        {
            await RestoreSettingsAsync(s);
        }
    }

    private static Task RestoreSettingsAsync(DbSession s)
    {
        var d = SchedulingSettingsDto.From(SchedulingSettings.Default);
        return Settings(s).UpdateAsync(new SchedulingSettingsRequest
        {
            AvailabilityDeadlineDay = d.AvailabilityDeadlineDay, AvailabilityDeadlineTime = d.AvailabilityDeadlineTime,
            MaxShiftsPerDay = d.MaxShiftsPerDay, PartTimeMaxWeeklyHours = d.PartTimeMaxWeeklyHours, MinRestHours = d.MinRestHours
        });
    }
}
