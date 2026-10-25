using ErsatzTV.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ErsatzTV.Infrastructure.Data.Configurations;

public class PlayoutItemConfiguration : IEntityTypeConfiguration<PlayoutItem>

{
    public void Configure(EntityTypeBuilder<PlayoutItem> builder)
    {
        builder.ToTable("PlayoutItem");

        builder.HasIndex(p => new { p.Start, p.Finish })
            .HasDatabaseName("IX_PlayoutItem_Start_Finish");

        builder.HasOne(pi => pi.MediaItem)
            .WithMany()
            .HasForeignKey(pi => pi.MediaItemId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
