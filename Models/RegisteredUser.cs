using Microsoft.AspNetCore.Identity;
using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Models;

public class RegisteredUser : IdentityUser<Guid>
{
    public DateTime CreatedDate { get; set; } = ProjectClock.Now;
    public DateTime EditedDate { get; set; } = ProjectClock.Now;
}
