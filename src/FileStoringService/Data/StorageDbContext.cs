using FileStoringService.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileStoringService.Data;

public sealed class StorageDbContext : DbContext
{
    public StorageDbContext(DbContextOptions<StorageDbContext> options)
        : base(options)
    {
    }

    public DbSet<StoredFile> Files => Set<StoredFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var file = modelBuilder.Entity<StoredFile>();
        file.ToTable("files");
        file.HasKey(f => f.Id);
        file.Property(f => f.StudentName).HasMaxLength(200).IsRequired();
        file.Property(f => f.AssignmentId).HasMaxLength(100).IsRequired();
        file.Property(f => f.OriginalFileName).HasMaxLength(255).IsRequired();
        file.Property(f => f.ContentType).HasMaxLength(255).IsRequired();
        file.Property(f => f.Sha256).HasMaxLength(64).IsRequired();
        file.Property(f => f.StoragePath).HasMaxLength(255).IsRequired();
        file.HasIndex(f => f.AssignmentId);
    }
}
