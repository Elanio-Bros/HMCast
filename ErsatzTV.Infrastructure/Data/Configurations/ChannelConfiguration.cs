using ErsatzTV.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace ErsatzTV.Infrastructure.Data.Configurations;

public class ChannelConfiguration : IEntityTypeConfiguration<Channel>
{
    private class NextEngineValueGenerator : ValueGenerator<int>
    {
        public override bool GeneratesTemporaryValues => false;
        public override int Next(EntityEntry entry) => 1;
    }

    private class NextModeValueGenerator : ValueGenerator<int>
    {
        public override bool GeneratesTemporaryValues => false;
        public override int Next(EntityEntry entry) => 4;
    }

    public void Configure(EntityTypeBuilder<Channel> builder)
    {
        builder.ToTable("Channel");

        builder.HasIndex(c => c.Number)
            .IsUnique();

        builder.Property(c => c.Name)
            .HasMaxLength(50)
            .HasColumnType("varchar(50)");

        builder.Property(c => c.IsEnabled)
            .HasDefaultValue(true);

        builder.Property(c => c.ShowInEpg)
            .HasDefaultValue(true);

        builder.Property(c => c.Mode)
            .HasDefaultValue(ChannelMode.Television);

        builder.HasMany(c => c.Playouts)
            .WithOne(p => p.Channel)
            .HasForeignKey(p => p.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(c => c.Artwork)
            .WithOne()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(c => c.Group)
            .IsRequired()
            .HasDefaultValue("ErsatzTV");

        builder.HasOne(i => i.MirrorSourceChannel)
            .WithMany()
            .HasForeignKey(i => i.MirrorSourceChannelId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);

        builder.Property<int>("StreamingEngine")
            .HasValueGenerator<NextEngineValueGenerator>();

        builder.Property<int>("StreamingMode")
            .HasValueGenerator<NextModeValueGenerator>();

        builder.HasOne(c => c.ScreenLayout)
            .WithMany()
            .HasForeignKey(c => c.ScreenLayoutId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);
    }
}
