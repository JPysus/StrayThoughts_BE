using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Cors;
using Microsoft.EntityFrameworkCore;
using StrayThoughts_BE.Data;
using StrayThoughts_BE.Models;
using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Controllers;

[EnableCors("StrayThoughtsCorsPolicy")]
[Authorize(Roles = "Admin")]
public class UserManagementController(UserManager<RegisteredUser> users, ApplicationDbContext db) : Controller
{
    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet("api/admin/users")]
    public async Task<IActionResult> List()
    {
        var result = await users.Users.AsNoTracking().OrderBy(user => user.UserName)
            .Select(user => new { user.Id, user.UserName, user.CreatedDate, user.EditedDate }).ToListAsync();
        return Ok(result);
    }

    [HttpGet("api/admin/users/{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user is null ? NotFound() : Ok(new { user.Id, user.UserName, user.CreatedDate, user.EditedDate });
    }

    [HttpPut("api/admin/users/{id:guid}/username")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateUsername(Guid id, [FromBody] UpdateUsernameDto dto)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        var username = dto.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username) || username.Length < 5 || username.Length > 20) return BadRequest(new { error = "Username is required and length must be between 6 to 20 characters." });
        user.EditedDate = ProjectClock.Now;
        var result = await users.SetUserNameAsync(user, username);
        if (!result.Succeeded) return BadRequest(new { errors = result.Errors.Select(error => error.Description) });
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPut("api/admin/users/{id:guid}/password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePassword(Guid id, [FromBody] UpdatePasswordDto dto)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        if (string.IsNullOrWhiteSpace(dto.Password)) return BadRequest(new { error = "Password is required." });
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, dto.Password);
        if (!result.Succeeded) return BadRequest(new { errors = result.Errors.Select(error => error.Description) });
        user.EditedDate = ProjectClock.Now;
        await db.SaveChangesAsync();
        return NoContent();
    }
}

public sealed class UpdateUsernameDto { public string? Username { get; set; } }
public sealed class UpdatePasswordDto { public string Password { get; set; } = string.Empty; }
