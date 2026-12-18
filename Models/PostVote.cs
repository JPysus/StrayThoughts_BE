using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Models;

public class PostVote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    public Post Post { get; set; } = null!;
    public Guid UserId { get; set; }
    public RegisteredUser User { get; set; } = null!;
    public bool IsUpvote { get; set; }
    public DateTime CreatedDate { get; set; } = ProjectClock.Now;
    public DateTime EditedDate { get; set; } = ProjectClock.Now;
}
