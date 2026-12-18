using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using StrayThoughts_BE.Models;
using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Controllers;

[EnableCors("StrayThoughtsCorsPolicy")]
[ApiController]
[Route("api/auth")]
public class IdentityApiController(UserManager<RegisteredUser> users, SignInManager<RegisteredUser> signInManager) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterUserDto dto)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var username = dto.Username.Trim();
        var user = new RegisteredUser { UserName = username, CreatedDate = ProjectClock.Now, EditedDate = ProjectClock.Now };
        var result = await users.CreateAsync(user, dto.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(error.Code, error.Description);
            }
            return ValidationProblem(ModelState);
        }

        return StatusCode(StatusCodes.Status201Created, new { userId = user.Id, username = user.UserName, user.CreatedDate, user.EditedDate });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginUserDto dto)
    {
        var user = await users.FindByNameAsync(dto.Username.Trim());
        if (user is null || !(await signInManager.CheckPasswordSignInAsync(user, dto.Password, lockoutOnFailure: true)).Succeeded)
        {
            return Unauthorized(new { error = "Invalid username or password." });
        }

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        await HttpContext.SignInAsync(IdentityConstants.BearerScheme, principal, new AuthenticationProperties
        {
            ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14),
            IsPersistent = false
        });
        return new EmptyResult();
    }

    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out var userId)) return Unauthorized();
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? Unauthorized() : Ok(new { userId = user.Id, username = user.UserName, user.CreatedDate, user.EditedDate });
    }
}

public sealed class RegisterUserDto
{
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.StringLength(20, MinimumLength = 1)]
    public string Username { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.StringLength(100)]
    public string Password { get; set; } = string.Empty;
}

public sealed class LoginUserDto
{
    [System.ComponentModel.DataAnnotations.Required]
    public string Username { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.Required]
    public string Password { get; set; } = string.Empty;
}
