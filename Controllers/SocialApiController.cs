using System.Security.Claims;
using System.Text;
using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StrayThoughts_BE.Data;
using StrayThoughts_BE.Models;
using StrayThoughts_BE.Utilities;

namespace StrayThoughts_BE.Controllers;

[EnableCors("StrayThoughtsCorsPolicy")]
[ApiController]
[Route("api")]
public class SocialApiController(ApplicationDbContext db) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("posts/{postId:guid}/user-hide")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> HidePost(Guid postId) => await SetPostHidden(postId, true);

    [HttpPost("posts/{postId:guid}/user-restore")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> RestorePost(Guid postId) => await SetPostHidden(postId, false);

    private async Task<IActionResult> SetPostHidden(Guid postId, bool hidden)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == postId && item.UserId == CurrentUserId);
        if (post is null) return NotFound();
        post.UserHideDatetime = hidden ? ProjectClock.Now : null;
        db.PostAuditLogs.Add(new PostAuditLog
        {
            PostId = post.Id,
            Action = hidden ? "UserHide" : "UserRestore",
            PerformedBy = User.Identity?.Name ?? CurrentUserId.ToString(),
            Timestamp = ProjectClock.Now,
            Details = hidden ? "Post hidden by its registered user." : "Post restored by its registered user.",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
        });
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPut("posts/{postId:guid}/appearance")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> UpdatePostAppearance(Guid postId, PostAppearanceDto dto)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == postId && item.UserId == CurrentUserId);
        if (post is null) return NotFound();
        if (!EmojiValidator.IsValid(dto.BadgeEmoji)) return BadRequest(new { error = "BadgeEmoji must be empty or contain only 1 emoji." });
        var themeKey = dto.ThemeKey?.Trim().ToLowerInvariant();
        var theme = await db.Themes.FirstOrDefaultAsync(item => item.Key == themeKey && item.DeletedAt == null);
        if (theme is null) return BadRequest(new { error = "An active theme is required." });
        var details = new StringBuilder();
        if (post.ThemeId != theme.Id) details.Append("Theme changed. ");
        if (post.BadgeEmoji != dto.BadgeEmoji) details.Append("Badge emoji changed.");
        post.ThemeId = theme.Id;
        post.BadgeEmoji = dto.BadgeEmoji;
        if (details.Length > 0) db.PostAuditLogs.Add(new PostAuditLog
        {
            PostId = post.Id,
            Action = "AppearanceUpdated",
            PerformedBy = User.Identity?.Name ?? CurrentUserId.ToString(),
            Timestamp = ProjectClock.Now,
            Details = details.ToString().Trim(),
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
        });
        await db.SaveChangesAsync();
        return Ok(new { post.Id, post.ThemeId, theme.Key, post.BadgeEmoji });
    }

    [HttpGet("posts/{postId:guid}/comments")]
    [AllowAnonymous]
    public async Task<IActionResult> Comments(Guid postId)
    {
        if (!await db.Posts.AnyAsync(post => post.Id == postId)) return NotFound();
        var currentUserId = await GetCurrentRegisteredUserIdAsync();
        var comments = await db.PostComments.AsNoTracking().Where(comment => comment.PostId == postId)
            .OrderBy(comment => comment.CreatedDate)
            .Select(comment => new
            {
                comment.Id,
                comment.PostId,
                comment.ParentCommentId,
                comment.UserId,
                Username = comment.User.UserName,
                Text = comment.DeletedDate == null ? comment.Text : "This comment has been deleted.",
                Deleted = comment.DeletedDate != null,
                comment.CreatedDate,
                Upvotes = comment.Votes.Count(vote => vote.IsUpvote),
                Downvotes = comment.Votes.Count(vote => !vote.IsUpvote),
                CurrentUserVote = currentUserId.HasValue
                    ? comment.Votes.Where(vote => vote.UserId == currentUserId.Value)
                        .Select(vote => vote.IsUpvote ? "up" : "down").FirstOrDefault()
                    : null
            }).ToListAsync();
        return Ok(comments);
    }

    [HttpPost("posts/{postId:guid}/comments")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> CreateComment(Guid postId, CreateCommentDto dto)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == postId);
        if (post is null) return NotFound();
        if (string.IsNullOrWhiteSpace(dto.Text) || dto.Text.Length > 2000) return BadRequest(new { error = "Comment text is required and cannot exceed 2000 characters." });
        if (dto.ParentCommentId.HasValue)
        {
            var parent = await db.PostComments.FirstOrDefaultAsync(comment => comment.Id == dto.ParentCommentId && comment.PostId == postId);
            if (parent is null) return BadRequest(new { error = "The parent comment does not exist on this post." });
            if (parent.ParentCommentId.HasValue) return BadRequest(new { error = "Replies to replies are not supported." });
        }
        var comment = new PostComment { PostId = postId, UserId = CurrentUserId, ParentCommentId = dto.ParentCommentId, Text = WebUtility.HtmlEncode(dto.Text.Trim()) };
        db.PostComments.Add(comment);
        db.CommentAuditLogs.Add(CreateCommentAudit(comment.Id, "Created", "Comment created."));
        db.CommentVotes.Add(new CommentVote { CommentId = comment.Id, UserId = CurrentUserId, IsUpvote = true });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Comments), new { postId }, new { comment.Id, comment.PostId, comment.ParentCommentId, comment.UserId, comment.Text, comment.CreatedDate, upvotes = 1, downvotes = 0, currentUserVote = "up" });
    }

    [HttpDelete("comments/{commentId:guid}")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> DeleteComment(Guid commentId)
    {
        var comment = await db.PostComments.FirstOrDefaultAsync(item => item.Id == commentId && item.UserId == CurrentUserId);
        if (comment is null) return NotFound();
        if (comment.DeletedDate is null)
        {
            comment.DeletedDate = ProjectClock.Now;
            db.CommentAuditLogs.Add(CreateCommentAudit(comment.Id, "Deleted", "Comment soft-deleted by its author."));
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    [HttpGet("users/me/posts")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> MyPosts()
    {
        var userId = CurrentUserId;
        var posts = await db.Posts.AsNoTracking()
            .Where(post => post.UserId == userId)
            .OrderByDescending(post => post.CreatedAt)
            .ThenByDescending(post => post.Id)
            .Select(post => new
            {
                post.Id,
                post.Title,
                post.Body,
                post.BadgeEmoji,
                post.CreatedAt,
                post.AdminHideDatetime,
                post.UserHideDatetime,
                Username = post.User == null ? null : post.User.UserName,
                CommentCount = post.Comments.Count,
                UpvoteCount = post.Votes.Count(vote => vote.IsUpvote),
                DownvoteCount = post.Votes.Count(vote => !vote.IsUpvote),
                CurrentUserVote = post.Votes.Where(vote => vote.UserId == userId)
                    .Select(vote => vote.IsUpvote ? "up" : "down").FirstOrDefault(),
                Theme = post.Theme == null ? null : new ThemeSummaryDto(post.Theme)
            })
            .ToListAsync();
        return Ok(posts);
    }

    [HttpGet("users/me/commented-posts")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> CommentedPosts()
    {
        var posts = await db.PostComments.Where(comment => comment.UserId == CurrentUserId).Select(comment => comment.Post)
            .Distinct().OrderByDescending(post => post.CreatedAt)
            .Select(post => new { post.Id, post.Title, post.Body, post.CreatedAt, post.AdminHideDatetime, post.UserHideDatetime })
            .ToListAsync();
        return Ok(posts);
    }

    [HttpPut("posts/{postId:guid}/vote")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> VotePost(Guid postId, VoteDto dto)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == postId);
        if (post is null) return NotFound();
        if (post.AdminHideDatetime != null || post.UserHideDatetime != null) return Conflict(new { error = "Voting is unavailable for hidden posts." });
        var vote = await db.PostVotes.FirstOrDefaultAsync(item => item.PostId == postId && item.UserId == CurrentUserId);
        if (vote is null) db.PostVotes.Add(new PostVote { PostId = postId, UserId = CurrentUserId, IsUpvote = dto.IsUpvote });
        else { vote.IsUpvote = dto.IsUpvote; vote.EditedDate = ProjectClock.Now; }
        await db.SaveChangesAsync();
        return Ok(new { postId, dto.IsUpvote });
    }

    [HttpDelete("posts/{postId:guid}/vote")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> RemovePostVote(Guid postId)
    {
        var vote = await db.PostVotes.FirstOrDefaultAsync(item => item.PostId == postId && item.UserId == CurrentUserId);
        if (vote is not null) { db.PostVotes.Remove(vote); await db.SaveChangesAsync(); }
        return NoContent();
    }

    [HttpPut("comments/{commentId:guid}/vote")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> VoteComment(Guid commentId, VoteDto dto)
    {
        var comment = await db.PostComments.Include(item => item.Post).FirstOrDefaultAsync(item => item.Id == commentId);
        if (comment is null) return NotFound();
        if (comment.DeletedDate != null || comment.Post.AdminHideDatetime != null || comment.Post.UserHideDatetime != null) return Conflict(new { error = "Voting is unavailable for deleted or hidden content." });
        var vote = await db.CommentVotes.FirstOrDefaultAsync(item => item.CommentId == commentId && item.UserId == CurrentUserId);
        if (vote is null) db.CommentVotes.Add(new CommentVote { CommentId = commentId, UserId = CurrentUserId, IsUpvote = dto.IsUpvote });
        else { vote.IsUpvote = dto.IsUpvote; vote.EditedDate = ProjectClock.Now; }
        await db.SaveChangesAsync();
        return Ok(new { commentId, dto.IsUpvote });
    }

    [HttpDelete("comments/{commentId:guid}/vote")]
    [Authorize(AuthenticationSchemes = "Identity.Bearer")]
    public async Task<IActionResult> RemoveCommentVote(Guid commentId)
    {
        var vote = await db.CommentVotes.FirstOrDefaultAsync(item => item.CommentId == commentId && item.UserId == CurrentUserId);
        if (vote is not null) { db.CommentVotes.Remove(vote); await db.SaveChangesAsync(); }
        return NoContent();
    }

    private async Task<Guid?> GetCurrentRegisteredUserIdAsync()
    {
        var bearerResult = await HttpContext.AuthenticateAsync(IdentityConstants.BearerScheme);
        var identityId = bearerResult.Succeeded
            ? bearerResult.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
            : null;
        return Guid.TryParse(identityId, out var userId) && await db.Users.AnyAsync(user => user.Id == userId)
            ? userId
            : null;
    }

    private CommentAuditLog CreateCommentAudit(Guid commentId, string action, string details) => new()
    {
        CommentId = commentId,
        Action = action,
        PerformedBy = User.Identity?.Name ?? CurrentUserId.ToString(),
        Timestamp = ProjectClock.Now,
        Details = details,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
    };
}

public sealed class PostAppearanceDto { public string? ThemeKey { get; set; } public string? BadgeEmoji { get; set; } }
public sealed class CreateCommentDto { public string Text { get; set; } = string.Empty; public Guid? ParentCommentId { get; set; } }
public sealed class VoteDto { public bool IsUpvote { get; set; } }
