namespace CableTray.Data;

using CableTray.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>SQLite 上下文。桌面单机应用，一个文件即全部数据。</summary>
public sealed class CableTrayDbContext : DbContext
{
    public CableTrayDbContext(DbContextOptions<CableTrayDbContext> options) : base(options)
    {
    }

    public DbSet<CableSpec> CableSpecs => Set<CableSpec>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        var spec = builder.Entity<CableSpec>();

        spec.ToTable("CableSpec");
        spec.HasKey(x => x.Id);

        spec.Property(x => x.Model).IsRequired().HasMaxLength(120);
        // 唯一索引：型号是清单引用库的唯一键
        spec.HasIndex(x => x.Model).IsUnique();

        spec.Property(x => x.Kind).HasConversion<int>();
        spec.Property(x => x.Source).HasMaxLength(20).HasDefaultValue(CableSource.User);
        spec.Property(x => x.VoltageLevel).HasMaxLength(40);
        spec.Property(x => x.Manufacturer).HasMaxLength(80);
        spec.Property(x => x.Remark).HasMaxLength(400);
    }
}
