using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using CarAnalyzer.Api.Assessments;

namespace CarAnalyzer.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext(options)
{
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Photo> Photos => Set<Photo>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Assessment>(entity =>
        {
            entity.Property(x => x.Vin).HasMaxLength(17);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.HasIndex(x => new { x.OwnerId, x.CreatedAt });
            entity.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(x => x.Photos).WithOne().HasForeignKey(x => x.AssessmentId);
        });
        builder.Entity<Photo>().Property(x => x.StorageKey).HasMaxLength(64);
        builder.Entity<Photo>().Property(x => x.ContentType).HasMaxLength(32);
    }
}
