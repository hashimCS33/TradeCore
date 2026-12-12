using CodeVerseTrade.Api.Common;
using CodeVerseTrade.Application.Features.Dashboard;
using CodeVerseTrade.Application.Features.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class DashboardAndReportsController(
    GetDashboardSummaryHandler dashboardHandler,
    GetOperationalReportsHandler reportsHandler) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard(CancellationToken ct) =>
        this.ToActionResult(await dashboardHandler.HandleAsync(ct));

    [HttpGet("reports/operational")]
    public async Task<IActionResult> GetOperationalReports(
        [FromQuery] string? salesPeriod = null,
        [FromQuery] string? date = null,
        CancellationToken ct = default) =>
        this.ToActionResult(await reportsHandler.HandleAsync(salesPeriod, date, ct));
}
