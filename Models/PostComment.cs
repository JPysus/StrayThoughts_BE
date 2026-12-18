using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Models;

public class PostComment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    public Post Post { get; set; } = null!;
    public Guid UserId { get; set; }
    public RegisteredUser User { get; set; } = null!;
    public Guid? ParentCommentId { get; set; }
    public PostComment? ParentComment { get; set; }
    public ICollection<PostComment> Replies { get; set; } = [];
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedDate { get; set; } = ProjectClock.Now;
    public DateTime? DeletedDate { get; set; }
    public ICollection<CommentVote> Votes { get; set; } = [];
}
