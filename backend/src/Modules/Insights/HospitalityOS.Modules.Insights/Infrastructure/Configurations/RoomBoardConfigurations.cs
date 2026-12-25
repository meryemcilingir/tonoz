using HospitalityOS.Modules.Insights.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Insights.Infrastructure.Configurations;

internal sealed class BoardRoomConfiguration : IEntityTypeConfiguration<BoardRoom>
{
    public void Configure(EntityTypeBuilder<BoardRoom> builder)
    {
        builder.ToTable("board_rooms");
        builder.HasKey(row => new { row.TenantId, row.RoomId });
        builder.Property(row => row.Number).HasMaxLength(16);
        builder.Property(row => row.Occupancy).HasMaxLength(32);
        builder.Property(row => row.Cleanliness).HasMaxLength(32);
        builder.Property(row => row.Privacy).HasMaxLength(16).HasDefaultValue("None");
        builder.HasIndex(row => new { row.TenantId, row.PropertyId });
    }
}

internal sealed class BoardRoomTypeConfiguration : IEntityTypeConfiguration<BoardRoomType>
{
    public void Configure(EntityTypeBuilder<BoardRoomType> builder)
    {
        builder.ToTable("board_room_types");
        builder.HasKey(row => new { row.TenantId, row.RoomTypeId });
        builder.Property(row => row.Code).HasMaxLength(16);
    }
}

internal sealed class BoardStayConfiguration : IEntityTypeConfiguration<BoardStay>
{
    public void Configure(EntityTypeBuilder<BoardStay> builder)
    {
        builder.ToTable("board_stays");
        builder.HasKey(row => new { row.TenantId, row.StayId });
        builder.HasIndex(row => new { row.TenantId, row.LineId });
    }
}

internal sealed class BoardArrivalConfiguration : IEntityTypeConfiguration<BoardArrival>
{
    public void Configure(EntityTypeBuilder<BoardArrival> builder)
    {
        builder.ToTable("board_arrivals");
        builder.HasKey(row => new { row.TenantId, row.LineId });
        builder.Property(row => row.From).HasColumnName("from_date");
        builder.Property(row => row.To).HasColumnName("to_date");
        builder.HasIndex(row => new { row.TenantId, row.PropertyId, row.RoomId });
    }
}

internal sealed class BoardPeriodConfiguration : IEntityTypeConfiguration<BoardPeriod>
{
    public void Configure(EntityTypeBuilder<BoardPeriod> builder)
    {
        builder.ToTable("board_periods");
        builder.HasKey(row => new { row.TenantId, row.PeriodId });
        builder.Property(row => row.State).HasMaxLength(32);
        builder.Property(row => row.From).HasColumnName("from_date");
        builder.Property(row => row.To).HasColumnName("to_date");
        builder.HasIndex(row => new { row.TenantId, row.PropertyId, row.RoomId });
    }
}

internal sealed class InsightsBusinessDateConfiguration : IEntityTypeConfiguration<InsightsBusinessDate>
{
    public void Configure(EntityTypeBuilder<InsightsBusinessDate> builder)
    {
        builder.ToTable("business_dates");
        builder.HasKey(row => new { row.TenantId, row.PropertyId });
    }
}

internal sealed class InsightsPropertyConfiguration : IEntityTypeConfiguration<InsightsProperty>
{
    public void Configure(EntityTypeBuilder<InsightsProperty> builder)
    {
        builder.ToTable("properties");
        builder.HasKey(row => new { row.TenantId, row.PropertyId });
        builder.Property(row => row.TimeZoneId).HasMaxLength(64);
    }
}

internal sealed class BoardSequenceConfiguration : IEntityTypeConfiguration<BoardSequence>
{
    public void Configure(EntityTypeBuilder<BoardSequence> builder)
    {
        builder.ToTable("board_sequences");
        builder.HasKey(row => new { row.TenantId, row.PropertyId });
    }
}
