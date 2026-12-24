using HospitalityOS.Modules.PropertySetup.Domain.Floors;
using HospitalityOS.Modules.PropertySetup.Domain.Rooms;
using HospitalityOS.Modules.PropertySetup.Domain.RoomTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.PropertySetup.Infrastructure.Configurations;

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("rooms");
        builder.HasKey(room => room.Id);
        builder.Property(room => room.Id).ValueGeneratedNever();
        builder.Property(room => room.Number).HasMaxLength(Room.NumberMaxLength);
        builder.Property(room => room.StaticQrCodeHash).HasMaxLength(32);
        builder.Property(room => room.Features);

        // Restrict: a floor or room type with rooms cannot be deleted (the handlers answer 409 first).
        builder.HasOne<Floor>().WithMany().HasForeignKey(room => room.FloorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RoomType>().WithMany().HasForeignKey(room => room.RoomTypeId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(room => new { room.TenantId, room.PropertyId, room.Number }).IsUnique();
        builder.HasIndex(room => new { room.TenantId, room.RoomTypeId });
        builder.HasIndex(room => new { room.TenantId, room.FloorId });

        // Global: the guest app's scanned code is located before any tenant is known (ADR-0022, TenantLocator).
        builder.HasIndex(room => room.StaticQrCodeHash).IsUnique();
    }
}
