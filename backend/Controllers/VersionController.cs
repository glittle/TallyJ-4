using Backend.DTOs.Public;
using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

/// <summary>
/// Anonymous build identity. Answered during SQL startup so a deploy can be
/// confirmed before migrate/seed finishes. Returns only version, commit, build
/// time, and build numbers.
/// </summary>
[ApiController]
[AllowAnonymous]
public class VersionController(IWebHostEnvironment environment) : ControllerBase
{
    /// <summary>
    /// Product version, source commit, UTC build time, and backend/frontend
    /// build numbers. Local and unstamped builds use <c>unknown</c> for the
    /// values CI fills in.
    /// </summary>
    [HttpGet("/api/version")]
    public ActionResult<ApiResponse<VersionInfoDto>> Get()
    {
        var repoRoot = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var info = BuildInfoReader.Read(
            BuildInfoReader.VersionPath(environment.ContentRootPath, repoRoot),
            BuildInfoReader.BackendInfoPath(environment.ContentRootPath, repoRoot),
            BuildInfoReader.FrontendInfoPath(environment.ContentRootPath, environment.WebRootPath));
        return Ok(ApiResponse<VersionInfoDto>.SuccessResponse(info));
    }
}
