using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TestGemini.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<CoachAthleteLink> CoachAthleteLinks => Set<CoachAthleteLink>();
    public DbSet<CoachSettings> CoachSettings => Set<CoachSettings>();
    public DbSet<PublishedPlan> PublishedPlans => Set<PublishedPlan>();
    public DbSet<SavedPlan> SavedPlans => Set<SavedPlan>();
    public DbSet<ExerciseCategory> ExerciseCategories => Set<ExerciseCategory>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<ExerciseMedia> ExerciseMedia => Set<ExerciseMedia>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<CoachAthleteLink>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Coach).WithMany().HasForeignKey(x => x.CoachId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Athlete).WithMany().HasForeignKey(x => x.AthleteId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CoachId, x.AthleteId }).IsUnique();
        });

        builder.Entity<CoachSettings>(e =>
        {
            e.HasKey(x => x.CoachId);
            e.HasOne(x => x.Coach).WithMany().HasForeignKey(x => x.CoachId);
            e.Property(x => x.GeminiApiKey).HasMaxLength(2000);
        });

        builder.Entity<PublishedPlan>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Coach).WithMany().HasForeignKey(x => x.CoachId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Athlete).WithMany().HasForeignKey(x => x.AthleteId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SavedPlan>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Coach).WithMany().HasForeignKey(x => x.CoachId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Title).HasMaxLength(200);
        });

        builder.Entity<ExerciseCategory>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Slug).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        builder.Entity<Exercise>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(50);
            e.Property(x => x.Title).HasMaxLength(500);
            e.Property(x => x.DifficultyScore).HasColumnType("decimal(4,2)");
            e.HasIndex(x => new { x.CategoryId, x.DifficultyScore });
            e.HasOne(x => x.Category).WithMany(c => c.Exercises).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ExerciseMedia>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.MediaType).HasMaxLength(20);
            e.Property(x => x.FileName).HasMaxLength(500);
            e.HasOne(x => x.Exercise).WithMany(ex => ex.Media).HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
