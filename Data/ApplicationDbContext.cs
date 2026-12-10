using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Administration;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Entities.Moderation;
using OpenAcademy.Entities.Tokens;
using OpenAcademy.Entities.Users;
using OpenAcademy.Entities.Users.RoleProfiles;
using Category = OpenAcademy.Entities.Courses.Category;

namespace OpenAcademy.Data;

public sealed class ApplicationDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>, IDataProtectionKeyContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }
    public DbSet<StudentProfile> StudentProfiles { get; set; }
    public DbSet<InstructorProfile> InstructorProfiles { get; set; }
    public DbSet<ModeratorProfile> ModeratorProfiles { get; set; }
    public DbSet<AdminProfile> AdminProfiles { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<Course> Courses { get; set; }
    public DbSet<Module> Modules { get; set; }
    public DbSet<Lesson> Lessons { get; set; }
    public DbSet<LessonCompletion> LessonCompletions { get; set; }
    public DbSet<LessonAsset> LessonAssets { get; set; }
    public DbSet<Enrollment> Enrollments { get; set; }
    public DbSet<Quiz> Quizzes { get; set; }
    public DbSet<QuizQuestion> QuizQuestions { get; set; }
    public DbSet<QuizOption> QuizOptions { get; set; }
    public DbSet<QuizAttempt> QuizAttempts { get; set; }
    public DbSet<QuizAnswer> QuizAnswers { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Report> Reports { get; set; }
    public DbSet<BannedWord> BannedWords { get; set; }
    public DbSet<ModeratorAlert> ModeratorAlerts { get; set; }
    public DbSet<AdminModerationAlert> AdminModerationAlerts { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }

    // Convention used below:
    //   entity classes  -> lengths, [Required], [Range]   (data annotations, as the team already does)
    //   this method     -> keys, relationships, delete behaviour, indexes, enum conversions,
    //                      DB defaults, check constraints
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // Identity's own tables first

        ConfigureUsers(builder);
        ConfigureCourses(builder);
        ConfigureModeration(builder);
        ConfigureAdministration(builder);
    }

    // ---------------------------------------------------------------- users & auth

    private static void ConfigureUsers(ModelBuilder builder)
    {
        builder.Entity<ApplicationUser>(b =>
        {
            b.Property(u => u.Id).ValueGeneratedNever(); // assigned in the User constructor (Guid.NewGuid())
            b.Property(u => u.Status).HasConversion<string>().HasMaxLength(32);
        });

        // Role profiles share their primary key with the user (1:1, no extra surrogate key).
        builder.Entity<StudentProfile>(b =>
        {
            b.HasKey(p => p.UserId);
            b.HasOne(p => p.User).WithOne(u => u.StudentProfile)
                .HasForeignKey<StudentProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<InstructorProfile>(b =>
        {
            b.HasKey(p => p.UserId);
            b.HasOne(p => p.User).WithOne(u => u.InstructorProfile)
                .HasForeignKey<InstructorProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ModeratorProfile>(b =>
        {
            b.HasKey(p => p.UserId);
            b.HasOne(p => p.User).WithOne(u => u.ModeratorProfile)
                .HasForeignKey<ModeratorProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AdminProfile>(b =>
        {
            b.HasKey(p => p.UserId);
            b.HasOne(p => p.User).WithOne(u => u.AdminProfile)
                .HasForeignKey<AdminProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RootProfile>(b =>
        {
            b.HasKey(p => p.UserId);
            b.HasOne(p => p.User).WithOne(u => u.RootProfile)
                .HasForeignKey<RootProfile>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(b =>
        {
            b.Property(t => t.Id).ValueGeneratedNever();

            b.HasOne(t => t.User).WithMany(u => u.RefreshTokens)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade); // tokens die with the account

            b.HasIndex(t => t.TokenHash).IsUnique(); // lookup on every refresh
            b.HasIndex(t => new { t.UserId, t.FamilyId }); // revoke a whole family / all of a user's tokens
            b.HasIndex(t => t.ExpiresAt); // cleanup job

            b.Ignore(t => t.IsExpired);
            b.Ignore(t => t.IsRevoked);
        });
    }

    // ---------------------------------------------------------------- courses

    private static void ConfigureCourses(ModelBuilder builder)
    {
        builder.Entity<Category>(b =>
        {
            b.HasIndex(c => c.Slug).IsUnique();
            b.HasIndex(c => c.Name).IsUnique();
            b.HasIndex(c => c.NormalizedName);
        });

        builder.Entity<Course>(b =>
        {
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Status).HasConversion<string>().HasMaxLength(32);

            // An instructor profile that still owns courses cannot be deleted.
            b.HasOne(c => c.InstructorProfile).WithMany(p => p.Courses)
                .HasForeignKey(c => c.InstructorId)
                .OnDelete(DeleteBehavior.Restrict);

            // Many-to-many: EF creates and manages the join table itself (CategoryCourse).
            // There is no entity class for it.
            b.HasMany(c => c.Categories).WithMany(cat => cat.Courses);
        });

        builder.Entity<Module>(b =>
        {
            b.Property(m => m.Id).ValueGeneratedNever();

            b.HasOne(m => m.Course).WithMany(c => c.Modules)
                .HasForeignKey(m => m.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            // Deliberately NOT unique: swapping two positions would violate a unique index mid-update.
            b.HasIndex(m => new { m.CourseId, m.Order });

            b.ToTable(t => t.HasCheckConstraint("CK_Modules_Order_NonNegative", "\"Order\" >= 0"));
        });

        builder.Entity<Lesson>(b =>
        {
            b.Property(l => l.Id).ValueGeneratedNever();

            b.HasOne(l => l.Module).WithMany(m => m.Lessons)
                .HasForeignKey(l => l.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(l => new { l.ModuleId, l.Order });

            b.ToTable(t => t.HasCheckConstraint("CK_Lessons_Order_NonNegative", "\"Order\" >= 0"));
        });

        builder.Entity<LessonCompletion>(b =>
        {
            b.HasKey(completion => new { completion.StudentId, completion.LessonId });
            b.Property(completion => completion.CompletedAt).HasDefaultValueSql("now()");
            b.HasOne(completion => completion.Lesson).WithMany()
                .HasForeignKey(completion => completion.LessonId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<StudentProfile>().WithMany()
                .HasForeignKey(completion => completion.StudentId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(completion => completion.LessonId);
        });

        builder.Entity<LessonAsset>(b =>
        {
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.Type).HasConversion<string>().HasMaxLength(32);
            b.Property(a => a.Status).HasConversion<string>().HasMaxLength(32);
            b.Property(a => a.CreatedAt).HasDefaultValueSql("now()");

            b.HasOne(a => a.Lesson).WithMany(l => l.LessonAssets)
                .HasForeignKey(a => a.LessonId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(a => new { a.LessonId, a.Order });

            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_LessonAssets_Order_NonNegative", "\"Order\" >= 0");
                t.HasCheckConstraint("CK_LessonAssets_SizeBytes_NonNegative", "\"SizeBytes\" >= 0");
            });
        });

        builder.Entity<Enrollment>(b =>
        {
            // One row per (student, course): withdrawing and re-enrolling flips Status on the same row.
            b.HasKey(e => new { e.StudentId, e.CourseId });

            b.Property(e => e.EnrollmentDate).HasDefaultValueSql("now()");
            b.Property(e => e.Status).HasConversion<string>().HasMaxLength(32);

            b.HasOne(e => e.StudentProfile).WithMany(p => p.Enrollments)
                .HasForeignKey(e => e.StudentId)
                .OnDelete(DeleteBehavior.Cascade);

            // A course with enrolled students cannot be hard-deleted. The service must catch this and return 409.
            b.HasOne(e => e.Course).WithMany(c => c.Enrollments)
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(e => e.CourseId); // "who is enrolled in this course" / enrollment counts
        });

        builder.Entity<Quiz>(b =>
        {
            b.Property(q => q.Id).ValueGeneratedNever();
            b.Property(q => q.PassingPercentage).HasDefaultValue(100);
            b.Property(q => q.Status).HasConversion<string>().HasMaxLength(32)
                .HasSentinel(QuizStatus.Published)
                .HasDefaultValue(QuizStatus.Published);
            b.HasOne(q => q.Course).WithMany(c => c.Quizzes)
                .HasForeignKey(q => q.CourseId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(q => q.Module).WithMany(m => m.Quizzes)
                .HasForeignKey(q => q.ModuleId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(q => q.CourseId);
            b.HasIndex(q => q.ModuleId);
            b.ToTable(t => t.HasCheckConstraint("CK_Quizzes_PassingPercentage", "\"PassingPercentage\" >= 0 AND \"PassingPercentage\" <= 100"));
        });

        builder.Entity<QuizQuestion>(b =>
        {
            b.Property(q => q.Id).ValueGeneratedNever();
            b.HasOne(q => q.Quiz).WithMany(quiz => quiz.Questions)
                .HasForeignKey(q => q.QuizId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(q => new { q.QuizId, q.Order });
            b.ToTable(t => t.HasCheckConstraint("CK_QuizQuestions_Order_NonNegative", "\"Order\" >= 0"));
        });

        builder.Entity<QuizOption>(b =>
        {
            b.Property(o => o.Id).ValueGeneratedNever();
            b.HasOne(o => o.Question).WithMany(q => q.Options)
                .HasForeignKey(o => o.QuestionId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(o => o.QuestionId);
        });

        builder.Entity<QuizAttempt>(b =>
        {
            b.Property(a => a.Id).ValueGeneratedNever();
            b.Property(a => a.SubmittedAt).HasDefaultValueSql("now()");
            b.HasOne(a => a.Quiz).WithMany(q => q.Attempts)
                .HasForeignKey(a => a.QuizId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(a => a.StudentProfile).WithMany(p => p.QuizAttempts)
                .HasForeignKey(a => a.StudentId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(a => new { a.QuizId, a.StudentId });
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_QuizAttempts_Percentage", "\"Percentage\" >= 0 AND \"Percentage\" <= 100");
                t.HasCheckConstraint("CK_QuizAttempts_Scores", "\"Score\" >= 0 AND \"Score\" <= \"TotalQuestions\"");
            });
        });

        builder.Entity<QuizAnswer>(b =>
        {
            b.HasKey(a => new { a.AttemptId, a.QuestionId });
            b.HasOne(a => a.Attempt).WithMany(attempt => attempt.Answers)
                .HasForeignKey(a => a.AttemptId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(a => a.Question).WithMany()
                .HasForeignKey(a => a.QuestionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(a => a.SelectedOption).WithMany()
                .HasForeignKey(a => a.SelectedOptionId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    // ---------------------------------------------------------------- moderation

    private static void ConfigureModeration(ModelBuilder builder)
    {
        builder.Entity<Report>(b =>
        {
            // Id is a long -> identity column by convention.
            b.Property(r => r.Version).IsConcurrencyToken();
            b.Property(r => r.Reason).HasConversion<string>().HasMaxLength(32);
            b.Property(r => r.ClosureReason).HasConversion<string>().HasMaxLength(32);

            // Report history must outlive any of the people involved, so nothing here cascades.
            b.HasOne(r => r.Issuer).WithMany(u => u.IssuedReports)
                .HasForeignKey(r => r.IssuerId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(r => r.AssignedTo).WithMany(m => m.AssignedReports)
                .HasForeignKey(r => r.AssignedToId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(r => r.ElevatedTo).WithMany(a => a.ElevatedReports)
                .HasForeignKey(r => r.ElevatedToId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(r => r.ClosedBy).WithMany(u => u.ClosedReports)
                .HasForeignKey(r => r.ClosedById).OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(r => new { r.ContentType, r.ContentId }); // "all reports about this lesson"
            b.HasIndex(r => r.ClosedAt); // open-queue queries

            b.Ignore(r => r.IsClosed);

            // Closing sets the three closure columns together, or none of them.
            b.ToTable(t => t.HasCheckConstraint(
                "CK_Reports_ClosureColumnsTogether",
                "(\"ClosedAt\" IS NULL AND \"ClosedById\" IS NULL AND \"ClosureReason\" IS NULL) OR " +
                "(\"ClosedAt\" IS NOT NULL AND \"ClosedById\" IS NOT NULL AND \"ClosureReason\" IS NOT NULL)"));
        });

        builder.Entity<BannedWord>(b =>
        {
            b.HasIndex(word => word.NormalizedWord).IsUnique();
        });

        builder.Entity<ModeratorAlert>(b =>
        {
            b.HasOne(alert => alert.Report).WithMany()
                .HasForeignKey(alert => alert.ReportId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(alert => alert.Moderator).WithMany()
                .HasForeignKey(alert => alert.ModeratorId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(alert => new { alert.ModeratorId, alert.ReadAt, alert.CreatedAt });
            b.HasIndex(alert => new { alert.ReportId, alert.ModeratorId }).IsUnique();
        });

        builder.Entity<AdminModerationAlert>(b =>
        {
            b.HasOne(alert => alert.Report).WithMany()
                .HasForeignKey(alert => alert.ReportId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(alert => alert.Admin).WithMany()
                .HasForeignKey(alert => alert.AdminId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(alert => new { alert.AdminId, alert.ReadAt, alert.CreatedAt });
            b.HasIndex(alert => new { alert.ReportId, alert.AdminId }).IsUnique();
        });
    }

    // ---------------------------------------------------------------- administration

    private static void ConfigureAdministration(ModelBuilder builder)
    {
        builder.Entity<AuditLog>(b =>
        {
            // Id is a long -> identity column by convention.
            b.Property(a => a.Timestamp).HasDefaultValueSql("now()");

            b.HasOne(a => a.Actor).WithMany(u => u.AuditLogs)
                .HasForeignKey(a => a.ActorId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(a => a.Timestamp);
            b.HasIndex(a => new { a.TargetType, a.TargetId });
        });
    }

    // ---------------------------------------------------------------- timestamps

    // SaveChanges() calls SaveChanges(true) and SaveChangesAsync(ct) calls SaveChangesAsync(true, ct),
    // so overriding these two covers every entry point.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Note: ExecuteUpdate/ExecuteDelete bypass this, so UpdatedAt is not touched by bulk updates.
    private void StampTimestamps()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<ITimestamped>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
