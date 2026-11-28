using FW.Application.Features.Scheduling;
using FW.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FW.API.Controllers;

/// <summary>
/// Định biên theo vị trí của ca (mặc định / theo thứ / theo ngày). Admin, HR (mọi chi nhánh), Quản lý (chi nhánh của mình).
/// </summary>
[Authorize(Roles = RoleNames.Managers)]
[Route("api/position-requirements")]
public class PositionRequirementsController : ApiControllerBase
{
    private readonly IPositionRequirementService _requirements;

    public PositionRequirementsController(IPositionRequirementService requirements)
    {
        _requirements = requirements;
    }

    /// <summary>Các bộ định biên theo vị trí còn hiệu lực của chi nhánh.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int? branchId, CancellationToken cancellationToken) =>
        Success(await _requirements.GetAsync(branchId, cancellationToken));

    /// <summary>Đặt (thay toàn bộ) số người theo chức vụ cho một ca trong một phạm vi.</summary>
    [HttpPut]
    public async Task<IActionResult> Save([FromBody] SavePositionRequirementRequest request, CancellationToken cancellationToken) =>
        Success(await _requirements.SaveAsync(request, cancellationToken), "Đã lưu định biên theo vị trí.");

    /// <summary>Bỏ bộ định biên của một phạm vi.</summary>
    [HttpDelete]
    public async Task<IActionResult> Delete([FromQuery] PositionRequirementKey key, CancellationToken cancellationToken)
    {
        await _requirements.DeleteAsync(key, cancellationToken);
        return Success("Đã bỏ định biên theo vị trí.");
    }
}
