using StrayThoughts_BE.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace StrayThoughts_BE.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<RegisteredUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostAuditLog> PostAuditLogs => Set<PostAuditLog>();
    public DbSet<Theme> Themes => Set<Theme>();
    public DbSet<PostComment> PostComments => Set<PostComment>();
    public DbSet<PostVote> PostVotes => Set<PostVote>();
    public DbSet<CommentVote> CommentVotes => Set<CommentVote>();
    public DbSet<CommentAuditLog> CommentAuditLogs => Set<CommentAuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<RegisteredUser>(entity =>
        {
            entity.Property(user => user.UserName).HasMaxLength(20).IsRequired();
            entity.Property(user => user.NormalizedUserName).HasMaxLength(20).IsRequired();
            entity.HasIndex(user => user.NormalizedUserName).IsUnique();
        });

        modelBuilder.Entity<Post>(entity =>
        {
            entity.HasKey(post => post.Id);
            entity.Property(post => post.Title).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(post => post.Body).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(post => post.BadgeEmoji).HasColumnType("nvarchar(32)").HasMaxLength(32).IsRequired(false);
            entity.Property(post => post.ThemeId).IsRequired();
            entity.HasOne(post => post.Theme)
                .WithMany(theme => theme.Posts)
                .HasForeignKey(post => post.ThemeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(post => post.AdminHideDatetime).IsRequired(false);
            entity.Property(post => post.UserHideDatetime).IsRequired(false);
            entity.Property(post => post.CreatedAt).HasDefaultValueSql("GETUTCDATE()");
            entity.HasOne(post => post.User).WithMany().HasForeignKey(post => post.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Theme>(entity =>
        {
            entity.HasKey(theme => theme.Id);
            entity.Property(theme => theme.Key).HasMaxLength(100).IsRequired();
            entity.Property(theme => theme.DisplayName).HasMaxLength(100).IsRequired();
            entity.Property(theme => theme.LightBg).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.LightBorder).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.LightText).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.DarkBg).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.DarkBorder).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.DarkText).HasColumnType("varchar(7)").HasMaxLength(7).IsRequired();
            entity.Property(theme => theme.CreatedAt).HasDefaultValueSql("GETUTCDATE()");
            entity.Property(theme => theme.UpdatedAt).HasDefaultValueSql("GETUTCDATE()");
            entity.Property(theme => theme.DeletedAt).IsRequired(false);
            entity.Property(theme => theme.AnimationName).HasMaxLength(100).IsRequired(false);
            entity.HasIndex(theme => theme.Key).IsUnique();
            entity.HasIndex(theme => theme.DisplayName).IsUnique();
            entity.HasCheckConstraint("CK_Themes_Key_Lowercase", "[Key] = LOWER([Key])");
            entity.HasCheckConstraint("CK_Themes_DisplayName_Lowercase", "[DisplayName] = LOWER([DisplayName])");
        });

        modelBuilder.Entity<PostComment>(entity =>
        {
            entity.HasKey(comment => comment.Id);
            entity.Property(comment => comment.Text).HasMaxLength(2000).IsRequired();
            entity.HasIndex(comment => new { comment.PostId, comment.CreatedDate });
            entity.HasOne(comment => comment.Post).WithMany(post => post.Comments).HasForeignKey(comment => comment.PostId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(comment => comment.User).WithMany().HasForeignKey(comment => comment.UserId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(comment => comment.ParentComment).WithMany(comment => comment.Replies).HasForeignKey(comment => comment.ParentCommentId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<PostVote>(entity =>
        {
            entity.HasKey(vote => vote.Id);
            entity.HasIndex(vote => new { vote.PostId, vote.UserId }).IsUnique();
            entity.HasOne(vote => vote.Post).WithMany(post => post.Votes).HasForeignKey(vote => vote.PostId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(vote => vote.User).WithMany().HasForeignKey(vote => vote.UserId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CommentVote>(entity =>
        {
            entity.HasKey(vote => vote.Id);
            entity.HasIndex(vote => new { vote.CommentId, vote.UserId }).IsUnique();
            entity.HasOne(vote => vote.Comment).WithMany(comment => comment.Votes).HasForeignKey(vote => vote.CommentId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(vote => vote.User).WithMany().HasForeignKey(vote => vote.UserId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CommentAuditLog>(entity =>
        {
            entity.HasKey(log => log.Id);
            entity.Property(log => log.Action).HasMaxLength(50).IsRequired();
            entity.Property(log => log.PerformedBy).HasMaxLength(100).IsRequired();
            entity.Property(log => log.Details).HasColumnType("nvarchar(max)");
            entity.Property(log => log.IpAddress).HasMaxLength(45);
        });

        //modelBuilder.Ignore<PostAuditLog>();
        modelBuilder.Entity<PostAuditLog>(entity =>
        {
            entity.HasKey(log => log.Id);
            entity.Property(log => log.Action).HasMaxLength(50).IsRequired();
            entity.Property(log => log.PerformedBy).HasMaxLength(100).IsRequired();
            entity.Property(log => log.Timestamp).HasDefaultValueSql("GETUTCDATE()");
            entity.Property(log => log.Details).HasColumnType("nvarchar(max)");
            entity.Property(log => log.IpAddress).HasMaxLength(45);
        });
    }
}
