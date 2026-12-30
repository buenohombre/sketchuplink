using Microsoft.EntityFrameworkCore;

namespace SketchupLink.Client.Data;

/// <summary>
/// PostgreSQL database of saved projects. Table and column names are snake_case
/// (UseSnakeCaseNamingConvention in Program.cs). The schema is managed by EF Core migrations
/// in the Migrations folder and applied at startup.
/// </summary>
public sealed class SketchupLinkDbContext(DbContextOptions<SketchupLinkDbContext> options)
    : DbContext(options)
{
    public const int IdMaxLength = 128;
    public const int NameMaxLength = 200;

    public DbSet<ProjectEntity> Projects => Set<ProjectEntity>();
    public DbSet<PanelContainerEntity> PanelContainers => Set<PanelContainerEntity>();
    public DbSet<PanelEntity> Panels => Set<PanelEntity>();
    public DbSet<DrillingEntity> Drillings => Set<DrillingEntity>();
    public DbSet<CutoutEntity> Cutouts => Set<CutoutEntity>();
    public DbSet<LayoutDrawingEntity> LayoutDrawings => Set<LayoutDrawingEntity>();
    public DbSet<LayoutDrawingContentEntity> LayoutDrawingContents => Set<LayoutDrawingContentEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectEntity>(project =>
        {
            project.ToTable("projects");
            project.HasKey(item => item.Id);
            project.Property(item => item.Id).HasMaxLength(IdMaxLength);
            project.Property(item => item.Name).HasMaxLength(NameMaxLength);
            project.HasMany(item => item.PanelContainers)
                .WithOne(container => container.Project)
                .HasForeignKey(container => container.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PanelContainerEntity>(container =>
        {
            container.ToTable("panel_containers");
            container.HasKey(item => item.Id);
            container.Property(item => item.Id).HasMaxLength(IdMaxLength);
            container.Property(item => item.ProjectId).HasMaxLength(IdMaxLength);
            container.Property(item => item.ParentContainerId).HasMaxLength(IdMaxLength);
            container.Property(item => item.Name).HasMaxLength(NameMaxLength);
            container.Property(item => item.Color).HasMaxLength(16);
            container.HasIndex(item => new { item.ProjectId, item.ParentContainerId, item.Position });
            // Deleting a container deletes its nested containers and their panels.
            container.HasMany(item => item.Children)
                .WithOne(child => child.ParentContainer)
                .HasForeignKey(child => child.ParentContainerId)
                .OnDelete(DeleteBehavior.Cascade);
            container.HasMany(item => item.Panels)
                .WithOne(panel => panel.Container)
                .HasForeignKey(panel => panel.ContainerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PanelEntity>(panel =>
        {
            panel.ToTable("panels");
            panel.HasKey(item => item.Id);
            panel.Property(item => item.Id).HasMaxLength(IdMaxLength);
            panel.Property(item => item.ContainerId).HasMaxLength(IdMaxLength);
            panel.Property(item => item.Name).HasMaxLength(NameMaxLength);
            panel.Property(item => item.FacesJson).HasColumnType("jsonb");
            panel.HasIndex(item => new { item.ContainerId, item.Position });
        });

        modelBuilder.Entity<DrillingEntity>(drilling =>
        {
            drilling.ToTable("drillings");
            drilling.HasKey(item => item.Id);
            drilling.Property(item => item.Id).HasMaxLength(IdMaxLength);
            drilling.Property(item => item.PanelId).HasMaxLength(IdMaxLength);
            drilling.Property(item => item.Name).HasMaxLength(NameMaxLength);
            drilling.Property(item => item.Preset).HasMaxLength(64);
            drilling.Property(item => item.HolesJson).HasColumnType("jsonb");
            drilling.HasIndex(item => new { item.PanelId, item.Position });
            // Stored separately from PanelEntity; deleting a panel cascades to its drillings.
            drilling.HasOne(item => item.Panel)
                .WithMany()
                .HasForeignKey(item => item.PanelId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CutoutEntity>(cutout =>
        {
            cutout.ToTable("cutouts");
            cutout.HasKey(item => item.Id);
            cutout.Property(item => item.Id).HasMaxLength(IdMaxLength);
            cutout.Property(item => item.PanelId).HasMaxLength(IdMaxLength);
            cutout.Property(item => item.Name).HasMaxLength(NameMaxLength);
            cutout.Property(item => item.Preset).HasMaxLength(64);
            cutout.Property(item => item.ShapesJson).HasColumnType("jsonb");
            cutout.HasIndex(item => new { item.PanelId, item.Position });
            // Stored separately from PanelEntity; deleting a panel cascades to its cutouts.
            cutout.HasOne(item => item.Panel)
                .WithMany()
                .HasForeignKey(item => item.PanelId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LayoutDrawingEntity>(drawing =>
        {
            drawing.ToTable("layout_drawings");
            drawing.HasKey(item => item.Id);
            drawing.Property(item => item.Id).HasMaxLength(IdMaxLength);
            drawing.Property(item => item.ProjectId).HasMaxLength(IdMaxLength);
            drawing.Property(item => item.Name).HasMaxLength(NameMaxLength);
            drawing.Property(item => item.FileName).HasMaxLength(260);
            drawing.Property(item => item.PageFormat).HasMaxLength(32);
            drawing.HasIndex(item => new { item.ProjectId, item.CreatedAt });
            drawing.HasOne(item => item.Project)
                .WithMany()
                .HasForeignKey(item => item.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LayoutDrawingContentEntity>(content =>
        {
            content.ToTable("layout_drawing_contents");
            content.HasKey(item => item.LayoutDrawingId);
            content.Property(item => item.LayoutDrawingId).HasMaxLength(IdMaxLength);
            content.HasOne(item => item.LayoutDrawing)
                .WithOne(drawing => drawing.BinaryContent)
                .HasForeignKey<LayoutDrawingContentEntity>(item => item.LayoutDrawingId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
