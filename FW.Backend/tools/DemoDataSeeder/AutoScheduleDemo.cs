using FW.Domain.Entities;
using FW.Domain.Enums;

namespace DemoDataSeeder;

/// <param name="Registered">Số người đã gửi lịch rảnh cho tuần trống.</param>
/// <param name="Secondary">Số người được khai báo kiêm nhiệm.</param>
/// <param name="Leaves">Số đơn nghỉ đã duyệt thêm vào tuần trống.</param>
internal sealed record AutoScheduleSummary(int Registered, int Secondary, int Leaves);

/// <summary>
/// Dữ liệu để demo tự phân ca (Task 6.7) cho tuần chưa có lịch: chức vụ kiêm nhiệm, vài đơn nghỉ đã duyệt, lịch rảnh đã gửi
/// và số người cần theo vị trí của ba ca demo. Tối Thứ Bảy cố ý cần nhiều pha chế hơn số người làm được để thấy cách báo thiếu.
/// Chạy sau cùng nên không làm đổi phần dữ liệu lịch sử sinh trước đó.
/// </summary>
internal static class AutoScheduleDemo
{
    /// <summary>Chi nhánh từ số nhân viên này trở lên cần nhiều người mỗi ca hơn.</summary>
    private const int LargeBranchWorkers = 14;

    private const int Morning = 0;
    private const int Evening = 2;
    private const int SaturdayOffset = 5;

    public static async Task<AutoScheduleSummary> SeedAsync(
        Db db, Random random, DateTime weekStart, DateTime now, IReadOnlyList<Person> workers, IReadOnlyList<Shift> shifts,
        int salesPosition, int baristaPosition, IReadOnlyDictionary<int, int> managerOf, int? annualLeaveTypeId, IReadOnlyList<LeaveRequest> leaves)
    {
        var weekEnd = weekStart.AddDays(6);
        var offDays = leaves.Where(l => l.Status == RequestStatus.Approved && l.StartDate >= weekStart && l.StartDate <= weekEnd)
            .Select(l => (l.UserId, Date: l.StartDate))
            .ToHashSet();
        var busyWithRequest = leaves.Where(l => l.StartDate >= weekStart && l.StartDate <= weekEnd).Select(l => l.UserId).ToHashSet();

        var secondary = new HashSet<int>();
        var newLeaves = new List<LeaveRequest>();
        var registered = 0;

        foreach (var branch in workers.GroupBy(w => w.Branch.Id))
        {
            var staff = branch.OrderBy(w => w.User.EmployeeCode, StringComparer.Ordinal).ToList();
            var manager = managerOf[branch.Key];

            // Cứ bốn người thì một người làm thay được vị trí còn lại
            foreach (var person in staff.Where((_, i) => i % 4 == 1))
            {
                var other = person.User.PositionId == salesPosition ? baristaPosition : salesPosition;
                await db.ExecAsync("INSERT INTO user_secondary_positions (user_id, position_id, created_by) VALUES (@U, @P, @By)",
                    new { U = person.Id, P = other, By = manager });
                secondary.Add(person.Id);
            }

            // Hai người toàn thời gian nghỉ phép một ngày trong tuần trống
            if (annualLeaveTypeId != null)
            {
                foreach (var person in staff.Where(w => w.FullTime && !busyWithRequest.Contains(w.Id)).OrderBy(_ => random.Next()).Take(2))
                {
                    var date = weekStart.AddDays(random.Next(5));
                    newLeaves.Add(new LeaveRequest
                    {
                        UserId = person.Id, BranchId = branch.Key, LeaveTypeId = annualLeaveTypeId.Value, StartDate = date, EndDate = date, DurationDays = 1,
                        Reason = "Nghỉ phép năm đã đăng ký từ trước", Status = RequestStatus.Approved, ApprovedBy = manager, ApprovedAt = now.AddDays(-1)
                    });
                    offDays.Add((person.Id, date));
                }
            }

            // Tối Thứ Bảy đông khách: cần thêm một pha chế so với số người rảnh, nên chỉ giữ một hai người làm được ca đó
            var large = staff.Count >= LargeBranchWorkers;
            var saturday = weekStart.AddDays(SaturdayOffset);
            var silentPartTimer = staff.FirstOrDefault(w => !w.FullTime);
            var baristas = staff.Where(w => w.User.PositionId == baristaPosition
                || (w.User.PositionId == salesPosition && secondary.Contains(w.Id))).ToList();
            var saturdayCrew = baristas.Where(w => w != silentPartTimer && !offDays.Contains((w.Id, saturday)))
                .OrderByDescending(w => w.FullTime)
                .Take(large ? 2 : 1)
                .ToHashSet();

            // Lịch rảnh: một người bán thời gian chưa gửi, một nửa số toàn thời gian chưa gửi. Pha chế ngoài nhóm tối Thứ Bảy
            // đều gửi (người toàn thời gian chưa gửi sẽ được coi là rảnh cả ca đó).
            var fullTimeIndex = 0;
            foreach (var person in staff)
            {
                var busySaturday = baristas.Contains(person) && !saturdayCrew.Contains(person);
                var silent = person.FullTime ? fullTimeIndex++ % 2 == 1 && !busySaturday : person == silentPartTimer;
                if (silent) continue;

                var slots = new HashSet<(DateTime, int)>();
                var days = Enumerable.Range(0, 7).OrderBy(_ => random.Next()).Take(person.FullTime ? random.Next(5, 7) : random.Next(4, 7));
                foreach (var day in days)
                {
                    var date = weekStart.AddDays(day);
                    if (person.FullTime)
                    {
                        slots.Add((date, Morning));
                        slots.Add((date, Morning + 1));
                        if (random.Chance(0.4)) slots.Add((date, Evening));
                    }
                    else
                    {
                        slots.Add((date, person.PreferredShiftIndex));
                        if (random.Chance(0.5)) slots.Add((date, random.Next(3)));
                    }
                }
                if (saturdayCrew.Contains(person)) slots.Add((saturday, Evening));
                if (busySaturday) slots.Remove((saturday, Evening));

                var weekId = await db.ScalarAsync<long>(
                    "INSERT INTO availability_weeks (user_id, week_start, submitted_at) VALUES (@U, @W, @At); SELECT LAST_INSERT_ID();",
                    new { U = person.Id, W = weekStart, At = now.AddHours(-random.Next(2, 48)) });
                foreach (var (date, shift) in slots)
                {
                    await db.ExecAsync("INSERT INTO availability_slots (week_id, work_date, shift_id) VALUES (@Id, @D, @S)",
                        new { Id = weekId, D = date, S = shifts[shift].Id });
                }
                registered++;
            }

            // Định biên: mỗi người tối đa một ca một ngày khi tự phân ca, nên tổng mỗi ngày bằng khoảng nửa số nhân viên
            var defaults = new[]
            {
                (Sales: large ? 2 : 1, Barista: 1),
                (Sales: large ? 2 : 1, Barista: 1),
                (Sales: 1, Barista: large ? 1 : 0)
            };
            for (var shift = 0; shift < defaults.Length; shift++)
            {
                await RequireAsync(shift, "default", salesPosition, defaults[shift].Sales);
                await RequireAsync(shift, "default", baristaPosition, defaults[shift].Barista);
            }

            // Bộ ngoại lệ theo thứ thay hẳn bộ mặc định nên ghi lại cả số thu ngân
            await RequireAsync(Evening, "dow:6", salesPosition, defaults[Evening].Sales);
            await RequireAsync(Evening, "dow:6", baristaPosition, saturdayCrew.Count + 1);

            async Task RequireAsync(int shift, string scope, int position, int headcount)
            {
                if (headcount == 0) return;
                await db.ExecAsync(
                    "INSERT INTO shift_position_requirements (branch_id, shift_id, scope_key, position_id, headcount, created_by) VALUES (@B, @S, @K, @P, @N, @By)",
                    new { B = branch.Key, S = shifts[shift].Id, K = scope, P = position, N = headcount, By = manager });
            }
        }

        await db.InsertManyAsync("leave_requests", newLeaves);
        if (newLeaves.Count > 0)
        {
            await db.ExecAsync("UPDATE leave_balances SET used_days = used_days + 1, remaining_days = remaining_days - 1 WHERE user_id IN @Ids AND year = @Year",
                new { Ids = newLeaves.Select(l => l.UserId).ToList(), Year = now.Year });
        }
        return new AutoScheduleSummary(registered, secondary.Count, newLeaves.Count);
    }
}
