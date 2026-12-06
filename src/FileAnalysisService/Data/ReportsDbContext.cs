using FileAnalysisService.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileAnalysisService.Data;

public sealed class ReportsDbContext : DbContext
{
    public ReportsDbContext(DbContextOptions<ReportsDbContext> options)
        : base(options)
    {
    }

    public DbSet<BuildReportEntity> Reports => Set<BuildReportEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var report = modelBuilder.Entity<BuildReportEntity>();
        report.ToTable("build_reports");
        report.HasKey(r => r.Id);
        report.HasIndex(r => r.SubmissionId).IsUnique();
        report.HasIndex(r => r.AssignmentId);
        report.Property(r => r.StudentName).HasMaxLength(200).IsRequired();
        report.Property(r => r.AssignmentId).HasMaxLength(100).IsRequired();
        report.Property(r => r.FileName).HasMaxLength(255).IsRequired();
        report.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
        report.Property(r => r.ProjectType).HasMaxLength(100).IsRequired();
        report.Property(r => r.Summary).IsRequired();
        report.Property(r => r.ChecksJson).IsRequired();
    }
}
