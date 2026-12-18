using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Models;

public class CommentAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommentId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string PerformedBy { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = ProjectClock.Now;
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}
