using FW.Application.Features.Scheduling;
using FW.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FW.API.Controllers;

/// <summary>
/// Đăng ký lịch rảnh theo tuần. Của mình: mọi tài khoản. Xem cả chi nhánh: Admin, HR (mọi chi nhánh), Quản lý (chi nhánh của mình).
/// </summary>
[Authorize]
public class AvailabilityController : ApiControllerBase
{
    private readonly IAvailabilityService _availability;

    public AvailabilityController(IAvailabilityService availability)
    {
        _availability = availability;
    }

    /// <summary>Lịch rảnh của tôi cho một tuần (bỏ trống = tuần sớm nhất còn đăng ký được). <c>weekStart</c> phải là Thứ Hai.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> GetMine([FromQuery] DateOnly? weekStart, CancellationToken cancellationToken) =>
        Success(await _availability.GetMineAsync(weekStart, cancellationToken));

    /// <summary>Nộp / sửa lịch rảnh của tôi (thay toàn bộ ca đã chọn của tuần) — chỉ trước hạn đăng ký.</summary>
    [HttpPut("me")]
    public async Task<IActionResult> SaveMine([FromBody] SaveAvailabilityRequest request, CancellationToken cancellationToken) =>
        Success(await _availability.SaveMineAsync(request, cancellationToken), "Đã lưu lịch rảnh.");

    /// <summary>Lịch rảnh của nhân sự đang làm việc ở chi nhánh, kèm người chưa đăng ký.</summary>
    [HttpGet]
    [Authorize(Roles = RoleNames.Managers)]
    public async Task<IActionResult> GetBranch([FromQuery] int? branchId, [FromQuery] DateOnly? weekStart, CancellationToken cancellationToken) =>
        Success(await _availability.GetBranchAsync(branchId, weekStart, cancellationToken));
}
