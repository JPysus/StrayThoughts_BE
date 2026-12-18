using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Cors;
using Microsoft.EntityFrameworkCore;
using StrayThoughts_BE.Data;

namespace StrayThoughts_BE.Controllers;

[EnableCors("StrayThoughtsCorsPolicy")]
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/comment-audit-logs")]
public class CommentAuditLogsController(ApplicationDbContext db) : Controller
{
    [HttpGet]
    [Route("~/CommentAuditLogs")]
    public IActionResult Index() => View();

    [HttpGet("list")]
    public async Task<IActionResult> List()
    {
        var logs = await db.CommentAuditLogs.AsNoTracking()
            .OrderByDescending(log => log.Timestamp)
            .Select(log => new { log.Id, log.CommentId, log.Action, log.PerformedBy, log.Timestamp, log.Details, log.IpAddress })
            .ToListAsync();
        return Ok(logs);
    }
}
