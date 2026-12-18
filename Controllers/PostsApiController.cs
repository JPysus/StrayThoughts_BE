using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StrayThoughts_BE.Data;
using StrayThoughts_BE.Models;
using StrayThoughts_BE.Utilities;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Net;
using System.Text;

namespace StrayThoughts_BE.Controllers;

[Authorize(Roles = "Admin,Public")]
[ApiController]
[Route("api/posts")]
public class PostsApiController(ApplicationDbContext db) : ControllerBase
{
    [HttpGet("datatable")]
    public async Task<IActionResult> DataTable([FromQuery] string? visibility = null)
    {
        var request = DataTableRequest.BindFromQuery(HttpContext.Request.Query);
        //var isAdmin = User.IsInRole("Admin");
        var query = db.Posts.AsNoTracking();
        var q = Request.Query;
        query = !string.Equals(visibility, "hidden", StringComparison.OrdinalIgnoreCase)
            ? query.Where(post => post.AdminHideDatetime == null && post.UserHideDatetime == null)
            : query.Where(post => post.AdminHideDatetime != null || post.UserHideDatetime != null);

        var recordsTotal = await query.CountAsync();
        var search = request.Search?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(post => post.Title.Contains(search) || post.Body.Contains(search));
        }

        var titleSearch = request.Columns?.ElementAtOrDefault(0)?.Search?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(titleSearch))
        {
            query = query.Where(post => post.Title.Contains(titleSearch));
        }

        var createdSearch = request.Columns?.ElementAtOrDefault(1)?.Search?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(createdSearch))
        {
            query = query.Where(post => post.CreatedAt.ToString().Contains(createdSearch));
        }

        var recordsFiltered = await query.CountAsync();
        query = ApplyOrdering(query, request.Order?.FirstOrDefault()?.Column, request.Order?.FirstOrDefault()?.Dir);

        var data = await query
            .Skip(Math.Max(request.Start, 0))
            .Take(request.Length is > 0 and <= 100 ? request.Length : 10)
            .Select(post => new
            {
                post.Id,
                post.Title,
                post.CreatedAt,
                AdminHideDatetime = post.AdminHideDatetime ?? post.UserHideDatetime,
                Username = post.User == null ? null : post.User.UserName,
                CommentCount = post.Comments.Count,
                UpvoteCount = post.Votes.Count(vote => vote.IsUpvote),
                DownvoteCount = post.Votes.Count(vote => !vote.IsUpvote)
            })
            .ToListAsync();

        return Ok(new { draw = request.Draw, recordsTotal, recordsFiltered, data });
    }

    [EnableCors("StrayThoughtsCorsPolicy")]
    [AllowAnonymous]
    [HttpGet("public/feed")]
    public async Task<IActionResult> PublicFeed(
        [FromQuery] string? cursor = null,
        [FromQuery] string? from = null,
        [FromQuery] string? to = null,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sort = "new",
        [FromQuery] string? timeframe = "all-time",
        [FromQuery] string? period = null)
    {
        sort = NormalizeFeedSort(sort ?? "new");
        timeframe = NormalizeVotePeriod(period ?? timeframe ?? "all-time");
        if (sort is not ("new" or "oldest" or "top-voted" or "most-downvoted"))
        {
            return BadRequest(new { error = "Sort must be new, oldest, top-voted, or most-downvoted." });
        }

        if (timeframe is not ("day" or "week" or "month" or "year" or "all-time"))
        {
            return BadRequest(new { error = "Timeframe must be day, week, month, year, or all-time." });
        }

        if (!TryDecodeFeedCursor(cursor, sort, timeframe, out var feedCursor))
        {
            return BadRequest(new { error = "The cursor is invalid or does not match the selected sort and period." });
        }

        DateTime? fromDate = null;
        DateTime? toDateExclusive = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (!DateOnly.TryParse(from, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fromLocalDate))
            {
                return BadRequest(new { error = "The from date must be a valid date." });
            }

            fromDate = fromLocalDate.ToDateTime(TimeOnly.MinValue);
        }

        if (!string.IsNullOrWhiteSpace(to))
        {
            if (!DateOnly.TryParse(to, CultureInfo.InvariantCulture, DateTimeStyles.None, out var toLocalDate))
            {
                return BadRequest(new { error = "The to date must be a valid date." });
            }

            toDateExclusive = toLocalDate.ToDateTime(TimeOnly.MinValue).AddDays(1);
        }

        if (fromDate.HasValue && toDateExclusive.HasValue && fromDate >= toDateExclusive)
        {
            return BadRequest(new { error = "The from date must be before or equal to the to date." });
        }

        pageSize = pageSize is > 0 and <= 100 ? pageSize : 20;

        var query = db.Posts
            .AsNoTracking()
            .Where(post => post.AdminHideDatetime == null && post.UserHideDatetime == null);

        if (fromDate.HasValue)
        {
            query = query.Where(post => post.CreatedAt >= fromDate.Value);
        }

        if (toDateExclusive.HasValue)
        {
            query = query.Where(post => post.CreatedAt < toDateExclusive.Value);
        }

        var currentUserId = await GetCurrentRegisteredUserIdAsync();
        var voteCutoff = GetVoteCutoff(timeframe);
        var countsUpvotes = sort == "top-voted";
        var rankedQuery = query.Select(post => new
        {
            Post = post,
            Score = sort == "new" || sort == "oldest"
                ? 0
                : post.Votes.Count(vote => vote.IsUpvote == countsUpvotes && vote.EditedDate >= voteCutoff)
        });

        if (feedCursor is not null)
        {
            rankedQuery = sort switch
            {
                "oldest" => rankedQuery.Where(row => row.Post.CreatedAt > feedCursor.CreatedAt ||
                    row.Post.CreatedAt == feedCursor.CreatedAt && row.Post.Id.CompareTo(feedCursor.Id) > 0),
                "top-voted" or "most-downvoted" => rankedQuery.Where(row => row.Score < feedCursor.Score ||
                    row.Score == feedCursor.Score && (row.Post.CreatedAt < feedCursor.CreatedAt ||
                        row.Post.CreatedAt == feedCursor.CreatedAt && row.Post.Id.CompareTo(feedCursor.Id) < 0)),
                _ => rankedQuery.Where(row => row.Post.CreatedAt < feedCursor.CreatedAt ||
                    row.Post.CreatedAt == feedCursor.CreatedAt && row.Post.Id.CompareTo(feedCursor.Id) < 0)
            };
        }

        var orderedQuery = sort switch
        {
            "oldest" => rankedQuery.OrderBy(row => row.Post.CreatedAt).ThenBy(row => row.Post.Id),
            "top-voted" or "most-downvoted" => rankedQuery.OrderByDescending(row => row.Score)
                .ThenByDescending(row => row.Post.CreatedAt).ThenByDescending(row => row.Post.Id),
            _ => rankedQuery.OrderByDescending(row => row.Post.CreatedAt).ThenByDescending(row => row.Post.Id)
        };

        var posts = await orderedQuery
            .Take(pageSize + 1)
            .Select(row => new
            {
                row.Post.Id,
                row.Post.Title,
                row.Post.Body,
                row.Post.BadgeEmoji,
                row.Post.CreatedAt,
                Username = row.Post.User == null ? null : row.Post.User.UserName,
                CommentCount = row.Post.Comments.Count,
                UpvoteCount = row.Post.Votes.Count(vote => vote.IsUpvote),
                DownvoteCount = row.Post.Votes.Count(vote => !vote.IsUpvote),
                CurrentUserVote = currentUserId.HasValue
                    ? row.Post.Votes.Where(vote => vote.UserId == currentUserId.Value)
                        .Select(vote => vote.IsUpvote ? "up" : "down").FirstOrDefault()
                    : null,
                SortVoteCount = row.Score,
                Theme = row.Post.Theme == null ? null : new ThemeSummaryDto(row.Post.Theme),
            })
            .ToListAsync();

        var hasMore = posts.Count > pageSize;
        var data = posts.Take(pageSize).ToList();
        var lastPost = data.LastOrDefault();
        var nextCursor = hasMore && lastPost is not null
            ? EncodeFeedCursor(sort, timeframe, lastPost.SortVoteCount, lastPost.CreatedAt, lastPost.Id)
            : null;

        return Ok(new
        {
            data,
            hasMore,
            nextCursor,
            sort,
            timeframe
        });
    }

    private static string NormalizeFeedSort(string value)
    {
        var normalized = value.Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
        return normalized switch
        {
            "topvoted" => "top-voted",
            "mostdownvoted" => "most-downvoted",
            _ => normalized
        };
    }

    private static string NormalizeVotePeriod(string value)
    {
        var normalized = value.Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
        return normalized switch
        {
            "past-day" => "day",
            "past-week" => "week",
            "past-month" => "month",
            "past-year" => "year",
            "all" or "alltime" => "all-time",
            _ => normalized
        };
    }

    private static DateTime GetVoteCutoff(string period)
    {
        var now = ProjectClock.Now;
        return period switch
        {
            "day" => now.AddDays(-1),
            "week" => now.AddDays(-7),
            "month" => now.AddMonths(-1),
            "year" => now.AddYears(-1),
            _ => DateTime.MinValue
        };
    }

    private static string EncodeFeedCursor(string sort, string period, int score, DateTime createdAt, Guid id)
    {
        var value = $"{sort}|{period}|{score.ToString(CultureInfo.InvariantCulture)}|{createdAt.Ticks.ToString(CultureInfo.InvariantCulture)}|{id:D}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static bool TryDecodeFeedCursor(string? cursor, string sort, string period, out FeedCursor? feedCursor)
    {
        feedCursor = null;
        if (string.IsNullOrWhiteSpace(cursor)) return true;

        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var value = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            var parts = value.Split('|');
            if (parts.Length == 5 && parts[0] == sort && parts[1] == period &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var score) &&
                long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) &&
                Guid.TryParse(parts[4], out var id) && ticks > DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
            {
                feedCursor = new FeedCursor(sort, period, score, new DateTime(ticks, DateTimeKind.Unspecified), id);
                return true;
            }

            if (parts.Length == 1 && sort == "new" && period == "all-time")
            {
                var legacyParts = parts[0].Split(':', 2);
                if (legacyParts.Length == 2 &&
                    long.TryParse(legacyParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) &&
                    Guid.TryParse(legacyParts[1], out id) && ticks > DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
                {
                    feedCursor = new FeedCursor(sort, period, 0, new DateTime(ticks, DateTimeKind.Unspecified), id);
                    return true;
                }
            }

            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record FeedCursor(string Sort, string Period, int Score, DateTime CreatedAt, Guid Id);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var query = db.Posts.AsNoTracking().Include(p => p.Theme).Include(p => p.User).Where(p => p.Id == id);
        var post = await query.FirstOrDefaultAsync();
        if (post is null) return NotFound();
        var currentUserId = await GetCurrentRegisteredUserIdAsync();
        var currentUserVote = currentUserId.HasValue
            ? await db.PostVotes.Where(vote => vote.PostId == post.Id && vote.UserId == currentUserId.Value)
                .Select(vote => vote.IsUpvote ? "up" : "down").FirstOrDefaultAsync()
            : null;
        return Ok(new
        {
            post.Id,
            post.Title,
            post.Body,
            post.BadgeEmoji,
            Theme = new { post.ThemeId, post.Theme.Key, post.Theme.DisplayName },
            post.CreatedAt,
            post.AdminHideDatetime,
            post.UserHideDatetime,
            Username = post.User?.UserName,
            CommentCount = await db.PostComments.CountAsync(comment => comment.PostId == post.Id),
            UpvoteCount = await db.PostVotes.CountAsync(vote => vote.PostId == post.Id && vote.IsUpvote),
            DownvoteCount = await db.PostVotes.CountAsync(vote => vote.PostId == post.Id && !vote.IsUpvote),
            CurrentUserVote = currentUserVote
        });
    }

    [EnableCors("StrayThoughtsCorsPolicy")]
    [AllowAnonymous]
    [HttpGet("public/{id:guid}")]
    public async Task<IActionResult> PublicDetails(Guid id)
    {
        var query = db.Posts.AsNoTracking().Include(p => p.Theme).Include(p => p.User).Where(p => p.Id == id).Where(p => p.AdminHideDatetime == null && p.UserHideDatetime == null);
        var post = await query.FirstOrDefaultAsync();
        if (post is null) return NotFound();
        var currentUserId = await GetCurrentRegisteredUserIdAsync();
        var currentUserVote = currentUserId.HasValue
            ? await db.PostVotes.Where(vote => vote.PostId == post.Id && vote.UserId == currentUserId.Value)
                .Select(vote => vote.IsUpvote ? "up" : "down").FirstOrDefaultAsync()
            : null;
        return Ok(new
        {
            post.Id,
            post.Title,
            post.Body,
            post.BadgeEmoji,
            post.CreatedAt,
            Username = post.User == null ? null : post.User.UserName,
            CommentCount = await db.PostComments.CountAsync(comment => comment.PostId == post.Id),
            UpvoteCount = await db.PostVotes.CountAsync(vote => vote.PostId == post.Id && vote.IsUpvote),
            DownvoteCount = await db.PostVotes.CountAsync(vote => vote.PostId == post.Id && !vote.IsUpvote),
            CurrentUserVote = currentUserVote,
            Theme = post.Theme == null ? null : new ThemeSummaryDto(post.Theme),
        });
        
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{id:guid}/hide")]
    public async Task<IActionResult> Hide(Guid id)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == id);
        if (post is null)
        {
            return NotFound();
        }

        post.AdminHideDatetime = ProjectClock.Now;
        db.PostAuditLogs.Add(CreateAuditLog(post.Id, "Hide", "Post hidden by admin."));
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id)
    {
        var post = await db.Posts.FirstOrDefaultAsync(item => item.Id == id);
        if (post is null)
        {
            return NotFound();
        }

        post.AdminHideDatetime = null;
        post.UserHideDatetime = null;
        db.PostAuditLogs.Add(CreateAuditLog(post.Id, "Restore", "Post restored by admin."));
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static IQueryable<Post> ApplyOrdering(IQueryable<Post> query, int? column, string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        return (column, descending) switch
        {
            (0, false) => query.OrderBy(post => post.Title),
            (0, true) => query.OrderByDescending(post => post.Title),
            (1, false) => query.OrderBy(post => post.CreatedAt),
            (1, true) => query.OrderByDescending(post => post.CreatedAt),
            _ => query.OrderByDescending(post => post.CreatedAt)
        };
    }

    [EnableCors("StrayThoughtsCorsPolicy")]
    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePostDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (!EmojiValidator.IsValid(dto.BadgeEmoji))
        {
            ModelState.AddModelError(nameof(dto.BadgeEmoji),
                $"BadgeEmoji must be empty or contain only 1 emoji");
            return BadRequest(ModelState);
        }

        // Sanitize inputs by HTML encoding plain text fields
        var sanitizedTitle = WebUtility.HtmlEncode(dto.Title.Trim());
        var sanitizedBody = WebUtility.HtmlEncode(dto.Body.Trim());
        var themeKey = dto.ThemeKey?.Trim().ToLowerInvariant();
        var theme = await db.Themes.FirstOrDefaultAsync(item => item.Key == themeKey && item.DeletedAt == null)
            ?? await db.Themes.FirstOrDefaultAsync(item => item.Key == Theme.DefaultKey && item.DeletedAt == null);
        if (theme is null)
        {
            ModelState.AddModelError(nameof(dto.ThemeKey), "An active default theme is required before creating posts.");
            return BadRequest(ModelState);
        }

        var creatorId = await GetCurrentRegisteredUserIdAsync();
        var post = new Post
        {
            Id = Guid.NewGuid(),
            Title = sanitizedTitle,
            Body = sanitizedBody,
            BadgeEmoji = dto.BadgeEmoji,
            ThemeId = theme.Id,
            UserId = creatorId,
            CreatedAt = ProjectClock.Now,
            AdminHideDatetime = null
        };

        db.Posts.Add(post);
        db.PostAuditLogs.Add(CreateAuditLog(post.Id, "Create", "Post created."));
        if (creatorId.HasValue) db.PostVotes.Add(new PostVote { PostId = post.Id, UserId = creatorId.Value, IsUpvote = true });
        await db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(PublicDetails),
            new { id = post.Id },
            new
            {
                post.Id,
                post.Title,
                post.Body,
                post.BadgeEmoji,
                Username = creatorId.HasValue ? await db.Users.Where(user => user.Id == creatorId.Value).Select(user => user.UserName).FirstOrDefaultAsync() : null,
                CommentCount = 0,
                UpvoteCount = creatorId.HasValue ? 1 : 0,
                DownvoteCount = 0,
                CurrentUserVote = creatorId.HasValue ? "up" : null,
                Theme = new { post.ThemeId, theme.Id, theme.Key, theme.DisplayName },
                post.CreatedAt,
                post.AdminHideDatetime
            }
        );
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

    private PostAuditLog CreateAuditLog(Guid postId, string action, string details)
    {
        return new PostAuditLog
        {
            PostId = postId,
            Action = action,
            PerformedBy = User.Identity?.Name ?? "Anonymous", // to check User.Identity, di ngani guamgamit ng identity
            Timestamp = ProjectClock.Now,
            Details = details,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
        };
    }
}

public sealed class CreatePostDto
{
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(30, ErrorMessage = "Title cannot exceed 30 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Body is required.")]
    [StringLength(1000, ErrorMessage = "Body cannot exceed 1000 characters.")]
    public string Body { get; set; } = string.Empty;

    public string? BadgeEmoji { get; set; }

    public string? ThemeKey { get; set; }
}
public sealed class DataTableRequest
{
    public int Draw { get; set; }
    public int Start { get; set; }
    public int Length { get; set; } = 10;
    public DataTableSearch? Search { get; set; }
    public List<DataTableOrder>? Order { get; set; }
    public List<DataTableColumn>? Columns { get; set; }// Helper method to extract sorting even when model binding fails on double brackets
    public static DataTableRequest BindFromQuery(IQueryCollection query)
    {
        var request = new DataTableRequest
        {
            Draw = int.TryParse(query["draw"], out var d) ? d : 0,
            Start = int.TryParse(query["start"], out var s) ? s : 0,
            Length = int.TryParse(query["length"], out var l) ? l : 10,
            Search = new DataTableSearch { Value = query["search[value]"] }
        };

        var orders = new List<DataTableOrder>();
        int index = 0;
        while (query.ContainsKey($"order[{index}][column]"))
        {
            if (int.TryParse(query[$"order[{index}][column]"], out var colIndex))
            {
                orders.Add(new DataTableOrder
                {
                    Column = colIndex,
                    Dir = query[$"order[{index}][dir]"]
                });
            }
            index++;
        }

        if (orders.Count > 0)
        {
            request.Order = orders;
        }

        return request;
    }
}

public sealed class DataTableColumn
{
    public DataTableSearch? Search { get; set; }
}

public sealed class DataTableSearch
{
    public string? Value { get; set; }
}

public sealed class DataTableOrder
{
    public int Column { get; set; }
    public string? Dir { get; set; }
}

public record ThemeSummaryDto(
    string Key, string DisplayName,
    string LightBg, string LightBorder, string LightText,
    string DarkBg, string DarkBorder, string DarkText,
    string? AnimationName
)
{
    public ThemeSummaryDto(Theme theme) : this(
        theme.Key, theme.DisplayName,
        theme.LightBg, theme.LightBorder, theme.LightText,
        theme.DarkBg, theme.DarkBorder, theme.DarkText,
        theme.AnimationName
    )
    { }
}