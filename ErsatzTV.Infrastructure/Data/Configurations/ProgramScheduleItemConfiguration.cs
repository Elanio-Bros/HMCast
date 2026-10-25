using ErsatzTV.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ErsatzTV.Infrastructure.Data.Configurations;

public class ProgramScheduleItemConfiguration : IEntityTypeConfiguration<ProgramScheduleItem>
{
    public void Configure(EntityTypeBuilder<ProgramScheduleItem> builder)
    {
        builder.ToTable("ProgramScheduleItem");

        builder.HasOne(i => i.Collection)
            .WithMany()
            .HasForeignKey(i => i.CollectionId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired(false);

        builder.HasOne(i => i.MediaItem)
            .WithMany()
            .HasForeignKey(i => i.MediaItemId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired(false);

        builder.HasOne(i => i.SmartCollection)
            .WithMany()
            .HasForeignKey(i => i.SmartCollectionId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired(false);

        builder.HasOne(i => i.Playlist)
            .WithMany()
            .HasForeignKey(i => i.PlaylistId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired(false);

        builder.HasMany(c => c.GraphicsElements)
            .WithMany(m => m.ProgramScheduleItems)
            .UsingEntity<ProgramScheduleItemGraphicsElement>(
                j => j.HasOne(ci => ci.GraphicsElement)
                    .WithMany(mi => mi.ProgramScheduleItemGraphicsElements)
                    .HasForeignKey(ci => ci.GraphicsElementId)
                    .OnDelete(DeleteBehavior.Cascade),
                j => j.HasOne(ci => ci.ProgramScheduleItem)
                    .WithMany(c => c.ProgramScheduleItemGraphicsElements)
                    .HasForeignKey(ci => ci.ProgramScheduleItemId)
                    .OnDelete(DeleteBehavior.Cascade),
                j => j.HasKey(ci => new { ci.ProgramScheduleItemId, ci.GraphicsElementId }));

        builder.HasOne(i => i.ScreenLayout)
            .WithMany()
            .HasForeignKey(i => i.ScreenLayoutId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);
    }
}
