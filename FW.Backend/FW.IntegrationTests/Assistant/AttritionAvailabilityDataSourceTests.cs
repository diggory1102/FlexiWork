using FW.Application.Common.Interfaces;
using FW.Application.Features.Attrition;
using FW.Domain.Entities;
using FW.Domain.Enums;
using FW.Infrastructure.Database;
using FW.Infrastructure.Repositories;

namespace FW.IntegrationTests.Assistant;

[Collection(DatabaseCollection.Name)]
public class AttritionAvailabilityDataSourceTests
{
    private static readonly DateOnly AsOf = new(2038, 3, 15);
    private static readonly DateOnly From = AsOf.AddDays(-70);
    private readonly DatabaseFixture _db;

    public AttritionAvailabilityDataSourceTests(DatabaseFixture db) => _db = db;

    private sealed class FixedClock : IDateTimeProvider
    {
        public DateTime Now => AsOf.ToDateTime(new TimeOnly(10, 0));
        public DateOnly Today => AsOf;
        public DateTime UtcNow => Now.AddHours(-7);
    }

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(0)]
    public Task Submitted_recent_drop_including_empty_weeks_contributes_to_score(int recentSlots) =>
        WithEmployeeAsync(async (session, employee, shift) =>
        {
            await SaveHistoryAsync(session, employee, shift, recentSlots);
            // Registration outside the requested window must not change either average.
            await SaveWeekAsync(session, employee, shift, From.AddDays(-7), 7);
            await SaveWeekAsync(session, employee, shift, AsOf, 7);

            var activity = await ReadAsync(session, employee);

            Assert.NotNull(activity.Availability);
            Assert.Equal(10, activity.Availability.Count);
            Assert.Equal(From, activity.Availability[0].WeekStart);
            Assert.Equal(AsOf.AddDays(-7), activity.Availability[^1].WeekStart);
            Assert.Equal(Enumerable.Repeat(6, 8).Concat(new[] { recentSlots, recentSlots }),
                activity.Availability.Select(r => r.Slots));
            var result = AttritionScorer.Assess(activity, AsOf, new AttritionOptions());
            Assert.True(result.DataSufficient);
            var signal = Assert.Single(result.Signals, s => s.Key == "availability");
            Assert.Equal(6d, signal.Baseline);
            Assert.Equal((double)recentSlots, signal.Recent);
            Assert.Equal(0.15, signal.Contribution);
            Assert.Equal(15, result.Score);
        });

    [SkippableFact]
    public Task Employee_without_availability_submissions_keeps_null_and_six_signals() =>
        WithEmployeeAsync(async (session, employee, _) =>
        {
            var activity = await ReadAsync(session, employee);

            Assert.Null(activity.Availability);
            var result = AttritionScorer.Assess(activity, AsOf, new AttritionOptions());
            Assert.True(result.DataSufficient);
            Assert.Equal(6, result.Signals.Count);
            Assert.DoesNotContain(result.Signals, s => s.Key == "availability");
            Assert.Equal(0, result.Score);
        });

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(9)]
    public Task Missing_week_is_unknown_instead_of_a_zero_registration(int missingWeek) =>
        WithEmployeeAsync(async (session, employee, shift) =>
        {
            await SaveHistoryAsync(session, employee, shift, recentSlots: 1, missingWeek: missingWeek);

            var activity = await ReadAsync(session, employee);

            Assert.Null(activity.Availability);
            var result = AttritionScorer.Assess(activity, AsOf, new AttritionOptions());
            Assert.True(result.DataSufficient);
            Assert.DoesNotContain(result.Signals, s => s.Key == "availability");
            Assert.Equal(0, result.Score);
        });

    private static async Task<EmployeeActivity> ReadAsync(DbSession session, User employee)
    {
        var source = new AttritionDataSource(session, new ReportRepository(session), new FixedClock());
        return (await source.GetActivitiesAsync(From, AsOf)).Single(a => a.UserId == employee.Id);
    }

    private static async Task SaveHistoryAsync(DbSession session, User employee, Shift shift, int recentSlots, int? missingWeek = null)
    {
        for (var w = 0; w < 10; w++)
        {
            if (w == missingWeek) continue;
            await SaveWeekAsync(session, employee, shift, From.AddDays(7 * w), w < 8 ? 6 : recentSlots);
        }
    }

    private static Task SaveWeekAsync(DbSession session, User employee, Shift shift, DateOnly week, int slots) =>
        new AvailabilityRepository(session).SaveAsync(employee.Id, week.ToDateTime(TimeOnly.MinValue),
            week.AddDays(-3).ToDateTime(new TimeOnly(10, 0)),
            Enumerable.Range(0, slots).Select(d => (week.AddDays(d).ToDateTime(TimeOnly.MinValue), shift.Id)).ToArray());

    private async Task WithEmployeeAsync(Func<DbSession, User, Shift, Task> test)
    {
        Skip.IfNot(_db.IsAvailable, _db.SkipReason);
        await using var session = _db.CreateSession();
        await session.BeginTransactionAsync();
        try
        {
            var code = $"AV{Guid.NewGuid():N}"[..12];
            var employee = new User
            {
                EmployeeCode = code, Email = $"{code}@test.local", FullName = code, PasswordHash = "x", BranchId = 1
            };
            var users = new UserRepository(session);
            await users.AddAsync(employee);
            var role = (await new RoleRepository(session).GetByNameAsync(RoleNames.Employee))!;
            await users.SetRolesAsync(employee.Id, new[] { role.Id });
            var shift = new Shift
            {
                ShiftCode = code, Name = code, BranchId = 1,
                StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(12)
            };
            await new ShiftRepository(session).AddAsync(shift);

            // Enough stable attendance in both windows to isolate availability's contribution.
            for (var w = 0; w < 10; w++)
            for (var d = 0; d < 2; d++)
            {
                var day = From.AddDays(7 * w + d).ToDateTime(TimeOnly.MinValue);
                var schedule = new Schedule
                {
                    UserId = employee.Id, ShiftId = shift.Id, BranchId = 1, WorkDate = day,
                    Status = ScheduleStatus.Scheduled, IsPublished = true, PublishedAt = day.AddDays(-5)
                };
                await new ScheduleRepository(session).AddAsync(schedule);
                await new AttendanceLogRepository(session).AddAsync(new AttendanceLog
                {
                    ScheduleId = schedule.Id, UserId = employee.Id, BranchId = 1, WorkDate = day,
                    CheckinTime = day.AddHours(8), CheckoutTime = day.AddHours(12),
                    CheckinImageUrl = "https://img.test/in.jpg", CheckinLat = 21m, CheckinLng = 105m,
                    CheckinDistance = 0, CheckinWifiMatched = true, CheckinFaceMatched = true,
                    ActualWorkHours = 4, Status = AttendanceStatus.Valid
                });
            }

            await test(session, employee, shift);
        }
        finally
        {
            await session.RollbackAsync();
        }
    }
}
