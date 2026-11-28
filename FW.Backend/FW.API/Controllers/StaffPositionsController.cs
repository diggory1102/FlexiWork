using FW.Application.Features.Scheduling;
using FW.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FW.API.Controllers;

/// <summary>Chức vụ chính và kiêm nhiệm của nhân sự chi nhánh. Admin, HR (mọi chi nhánh), Quản lý (chi nhánh của mình).</summary>
[Authorize(Roles = RoleNames.Managers)]
[Route("api/staff-positions")]
public class StaffPositionsController : ApiControllerBase
{
    private readonly IStaffPositionService _staffPositions;

    public StaffPositionsController(IStaffPositionService staffPositions)
    {
        _staffPositions = staffPositions;
    }

    [HttpGet]
    public async Task<IActionResult> GetBranch([FromQuery] int? branchId, CancellationToken cancellationToken) =>
        Success(await _staffPositions.GetBranchAsync(branchId, cancellationToken));

    /// <summary>Thay toàn bộ chức vụ kiêm nhiệm của một nhân viên.</summary>
    [HttpPut("{userId:int}")]
    public async Task<IActionResult> SetSecondary(int userId, [FromBody] SecondaryPositionsRequest request,
        CancellationToken cancellationToken) =>
        Success(await _staffPositions.SetSecondaryAsync(userId, request, cancellationToken), "Đã lưu chức vụ kiêm nhiệm.");
}
