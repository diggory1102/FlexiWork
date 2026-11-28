using System.Text;
using Dapper;
using FW.Application.Common.Interfaces.Persistence;
using FW.Domain.Entities;
using FW.Domain.Services;
using FW.Infrastructure.Database;

namespace FW.Infrastructure.Repositories;

public class AvailabilityRepository : BaseRepository<AvailabilityWeek, long>, IAvailabilityRepository
{
    public AvailabilityRepository(DbSession session) : base(session)
    {
    }

    protected override string TableName => "availability_weeks";

    public async Task<IReadOnlyList<AvailabilityWeek>> GetWeeksAsync(IEnumerable<int> userIds, DateTime weekStart,
        CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return Array.Empty<AvailabilityWeek>();
        return await QueryAsync<AvailabilityWeek>($"{SelectFrom} WHERE `user_id` IN @Ids AND `week_start` = @WeekStart",
            new { Ids = ids, WeekStart = weekStart.Date }, cancellationToken);
    }

    public async Task<IReadOnlyList<AvailabilitySlot>> GetSlotsAsync(IEnumerable<long> weekIds, CancellationToken cancellationToken = default)
    {
        var ids = weekIds.Distinct().ToArray();
        if (ids.Length == 0) return Array.Empty<AvailabilitySlot>();
        const string sql = """
            SELECT `week_id` AS WeekId, `work_date` AS WorkDate, `shift_id` AS ShiftId
            FROM `availability_slots`
            WHERE `week_id` IN @Ids
            ORDER BY `week_id`, `work_date`, `shift_id`
            """;
        return await QueryAsync<AvailabilitySlot>(sql, new { Ids = ids }, cancellationToken);
    }

    public async Task SaveAsync(int userId, DateTime weekStart, DateTime submittedAt, IReadOnlyCollection<(DateTime WorkDate, int ShiftId)> slots,
        CancellationToken cancellationToken = default)
    {
        const string upsert = """
            INSERT INTO `availability_weeks` (`user_id`, `week_start`, `submitted_at`) VALUES (@UserId, @WeekStart, @SubmittedAt)
            ON DUPLICATE KEY UPDATE `submitted_at` = VALUES(`submitted_at`)
            """;
        var key = new { UserId = userId, WeekStart = weekStart.Date, SubmittedAt = submittedAt };
        await ExecuteAsync(upsert, key, cancellationToken);
        var weekId = await ExecuteScalarAsync<long>(
            "SELECT `id` FROM `availability_weeks` WHERE `user_id` = @UserId AND `week_start` = @WeekStart", key, cancellationToken);

        await ExecuteAsync("DELETE FROM `availability_slots` WHERE `week_id` = @WeekId", new { WeekId = weekId }, cancellationToken);
        if (slots.Count == 0) return;

        var sql = new StringBuilder("INSERT INTO `availability_slots` (`week_id`, `work_date`, `shift_id`) VALUES ");
        var parameters = new DynamicParameters(new { WeekId = weekId });
        var i = 0;
        foreach (var (date, shiftId) in slots)
        {
            if (i > 0) sql.Append(", ");
            sql.Append($"(@WeekId, @D{i}, @S{i})");
            parameters.Add($"D{i}", date.Date);
            parameters.Add($"S{i}", shiftId);
            i++;
        }
        await ExecuteAsync(sql.ToString(), parameters, cancellationToken);
    }
}

public class ShiftPositionRequirementRepository : BaseRepository<ShiftPositionRequirement>, IShiftPositionRequirementRepository
{
    public ShiftPositionRequirementRepository(DbSession session) : base(session)
    {
    }

    protected override string TableName => "shift_position_requirements";
    protected override string DefaultOrderBy => "`shift_id`, `scope_key`, `position_id`";

    private const string LivePosition = "`position_id` IN (SELECT `id` FROM `positions` WHERE `is_deleted` = 0)";

    public Task<IReadOnlyList<ShiftPositionRequirement>> GetForRangeAsync(int branchId, DateTime fromDate, DateTime toDate,
        CancellationToken cancellationToken = default)
    {
        // scope_key dạng "date:yyyy-MM-dd" so sánh theo thứ tự chữ chính là thứ tự ngày
        var sql = $"""
            {SelectFrom}
            WHERE `branch_id` = @BranchId AND {LivePosition}
              AND (`scope_key` = @DefaultKey OR `scope_key` LIKE @WeekdayLike OR `scope_key` BETWEEN @FromKey AND @ToKey)
            ORDER BY {DefaultOrderBy}
            """;
        return QueryAsync<ShiftPositionRequirement>(sql, new
        {
            BranchId = branchId,
            PositionStaffing.DefaultKey,
            WeekdayLike = ShiftStaffing.WeekdayPrefix + "%",
            FromKey = ShiftStaffing.DateKey(fromDate),
            ToKey = ShiftStaffing.DateKey(toDate)
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ShiftPositionRequirement>> GetUpcomingAsync(int branchId, DateTime fromDate,
        CancellationToken cancellationToken = default)
    {
        var sql = $"""
            {SelectFrom}
            WHERE `branch_id` = @BranchId AND {LivePosition}
              AND (`scope_key` = @DefaultKey OR `scope_key` LIKE @WeekdayLike
                   OR (`scope_key` LIKE @DateLike AND `scope_key` >= @FromKey))
            ORDER BY {DefaultOrderBy}
            """;
        return QueryAsync<ShiftPositionRequirement>(sql, new
        {
            BranchId = branchId,
            PositionStaffing.DefaultKey,
            WeekdayLike = ShiftStaffing.WeekdayPrefix + "%",
            DateLike = ShiftStaffing.DatePrefix + "%",
            FromKey = ShiftStaffing.DateKey(fromDate)
        }, cancellationToken);
    }

    public async Task ReplaceScopeAsync(int branchId, int shiftId, string scopeKey, IReadOnlyCollection<ShiftPositionRequirement> rows,
        CancellationToken cancellationToken = default)
    {
        await DeleteScopeAsync(branchId, shiftId, scopeKey, cancellationToken);
        const string sql = """
            INSERT INTO `shift_position_requirements` (`branch_id`, `shift_id`, `scope_key`, `position_id`, `headcount`, `created_by`)
            VALUES (@BranchId, @ShiftId, @ScopeKey, @PositionId, @Headcount, @CreatedBy)
            ON DUPLICATE KEY UPDATE `headcount` = VALUES(`headcount`), `created_by` = VALUES(`created_by`)
            """;
        foreach (var row in rows)
        {
            await ExecuteAsync(sql, new
            {
                BranchId = branchId, ShiftId = shiftId, ScopeKey = scopeKey, row.PositionId, row.Headcount, row.CreatedBy
            }, cancellationToken);
        }
    }

    public Task<int> DeleteScopeAsync(int branchId, int shiftId, string scopeKey, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            "DELETE FROM `shift_position_requirements` WHERE `branch_id` = @BranchId AND `shift_id` = @ShiftId AND `scope_key` = @ScopeKey",
            new { BranchId = branchId, ShiftId = shiftId, ScopeKey = scopeKey }, cancellationToken);
}

public class UserSecondaryPositionRepository : IUserSecondaryPositionRepository
{
    private readonly DbSession _session;

    public UserSecondaryPositionRepository(DbSession session)
    {
        _session = session;
    }

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<int>>> GetByUserIdsAsync(IEnumerable<int> userIds,
        CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<int, IReadOnlyList<int>>();

        const string sql = """
            SELECT sp.`user_id` AS UserId, sp.`position_id` AS PositionId
            FROM `user_secondary_positions` sp
            JOIN `positions` p ON p.`id` = sp.`position_id` AND p.`is_deleted` = 0
            WHERE sp.`user_id` IN @Ids
            ORDER BY sp.`user_id`, p.`title`
            """;
        var connection = await _session.GetConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<(int UserId, int PositionId)>(
            new CommandDefinition(sql, new { Ids = ids }, _session.Transaction, cancellationToken: cancellationToken));
        return rows.GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Select(r => r.PositionId).ToList());
    }

    public async Task ReplaceAsync(int userId, IReadOnlyCollection<int> positionIds, int? createdBy, CancellationToken cancellationToken = default)
    {
        var connection = await _session.GetConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM `user_secondary_positions` WHERE `user_id` = @UserId",
            new { UserId = userId }, _session.Transaction, cancellationToken: cancellationToken));

        foreach (var positionId in positionIds)
        {
            await connection.ExecuteAsync(new CommandDefinition("""
                INSERT INTO `user_secondary_positions` (`user_id`, `position_id`, `created_by`) VALUES (@UserId, @PositionId, @CreatedBy)
                ON DUPLICATE KEY UPDATE `created_by` = VALUES(`created_by`)
                """, new { UserId = userId, PositionId = positionId, CreatedBy = createdBy }, _session.Transaction, cancellationToken: cancellationToken));
        }
    }
}
