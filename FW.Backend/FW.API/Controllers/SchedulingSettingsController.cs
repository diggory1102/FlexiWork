using FW.Application.Features.Scheduling;
using FW.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FW.API.Controllers;

/// <summary>Cài đặt đăng ký lịch rảnh và tự phân ca. Xem: Admin, HR, Quản lý. Sửa (áp dụng toàn công ty): Admin, HR.</summary>
[Authorize(Roles = RoleNames.Managers)]
[Route("api/scheduling-settings")]
public class SchedulingSettingsController : ApiControllerBase
{
    private readonly ISchedulingSettingsService _settings;

    public SchedulingSettingsController(ISchedulingSettingsService settings)
    {
        _settings = settings;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Success(SchedulingSettingsDto.From(await _settings.GetAsync(cancellationToken)));

    [HttpPut]
    [Authorize(Roles = RoleNames.AdminOrHr)]
    public async Task<IActionResult> Update([FromBody] SchedulingSettingsRequest request, CancellationToken cancellationToken) =>
        Success(SchedulingSettingsDto.From(await _settings.UpdateAsync(request, cancellationToken)), "Đã lưu cài đặt xếp lịch.");
}
