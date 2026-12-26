using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.PropertySetup.Features.Common;
using HospitalityOS.Modules.PropertySetup.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.PropertySetup.Api;

/// <summary><see cref="IPropertySetupApi"/> over the module's tables, filtered to the current tenant (T1) and by RLS (T2).</summary>
internal sealed class PropertySetupApi(PropertySetupDbContext db, ITenantContext tenant, IIntegrationEventPublisher publisher, IClock clock) : IPropertySetupApi
{
    public async Task<PropertySettingsInfo?> GetSettingsAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId, cancellationToken);
        return settings is null
            ? null
            : new PropertySettingsInfo(
                settings.PropertyId, settings.TimeZoneId, settings.Currency, settings.CheckInTime, settings.CheckOutTime, settings.ReversalLimit.Amount, settings.InspectionRequired, settings.OosWarningDays, settings.DefaultLanguage);
    }

    public async Task<IReadOnlyList<RoomTypeInfo>> GetRoomTypesAsync(PropertyId propertyId, CancellationToken cancellationToken) =>
        await db.RoomTypes.AsNoTracking()
            .Where(type => type.PropertyId == propertyId)
            .OrderBy(type => type.Code)
            .Select(type => new RoomTypeInfo(
                type.Id,
                type.Code,
                type.Name,
                type.BaseOccupancy,
                type.MaxOccupancy,
                db.Rooms.Count(room => room.RoomTypeId == type.Id && room.IsActive)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RoomInfo>> GetRoomsAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rooms = await (
            from room in db.Rooms.AsNoTracking()
            join floor in db.Floors.AsNoTracking() on room.FloorId equals floor.Id
            where room.PropertyId == propertyId
            select new { room.Id, room.Number, Floor = floor.Number, room.RoomTypeId, room.IsActive })
            .ToListAsync(cancellationToken);
        return rooms
            .OrderBy(room => room.Floor)
            .ThenBy(room => room.Number.Length)
            .ThenBy(room => room.Number, StringComparer.Ordinal)
            .Select(room => new RoomInfo(room.Id, room.Number, room.Floor, room.RoomTypeId, room.IsActive))
            .ToList();
    }

    public async Task<RoomInfo?> LockRoomAsync(PropertyId propertyId, RoomId roomId, bool exclusive, CancellationToken cancellationToken)
    {
        // A row lock is held to the end of the transaction, so this only means something inside a unit of work.
        if (exclusive)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM property.rooms WHERE id = {roomId.Value} AND property_id = {propertyId.Value} FOR UPDATE", cancellationToken);
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM property.rooms WHERE id = {roomId.Value} AND property_id = {propertyId.Value} FOR SHARE", cancellationToken);
        }

        return (await GetRoomsAsync(propertyId, cancellationToken)).SingleOrDefault(room => room.Id == roomId);
    }

    public async Task<Result> DeactivateRoomAsync(PropertyId propertyId, RoomId roomId, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(candidate => candidate.Id == roomId && candidate.PropertyId == propertyId, cancellationToken);
        if (room is null)
        {
            return PropertySetupErrors.RoomNotFound;
        }

        if (room.Deactivate(clock))
        {
            await db.SaveChangesAsync(cancellationToken);
            var floor = await db.Floors.SingleAsync(candidate => candidate.Id == room.FloorId, cancellationToken);
            await publisher.PublishRoomChangedAsync(room, floor, previousRoomType: null, cancellationToken);
        }

        return Result.Success();
    }

    public async Task<RoomInfo?> FindRoomByQrCodeAsync(string code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(code) || code.Length > GuestSecret.MaxLength || tenant.PropertyId is not { } propertyId)
        {
            return null;
        }

        var hash = GuestSecret.Hash(code);
        var room = await db.Rooms.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId && candidate.IsActive && candidate.StaticQrCodeHash == hash, cancellationToken);
        if (room is null)
        {
            return null;
        }

        var floor = await db.Floors.AsNoTracking().SingleAsync(candidate => candidate.Id == room.FloorId, cancellationToken);
        return new RoomInfo(room.Id, room.Number, floor.Number, room.RoomTypeId, room.IsActive);
    }
}

/// <summary><see cref="IRoomQrCodeLocator"/> over the building block's tenant locator (<see cref="RoomQrCodeLocator.Name"/>).</summary>
internal sealed class RoomQrCodeLocator(ITenantLocator locator) : IRoomQrCodeLocator
{
    public const string Name = "property.room-qr-code";

    public static readonly TenantLocatorTable Table = new(Name, PropertySetupDbContext.Schema, "rooms", "static_qr_code_hash");

    public Task<bool> EnterTenantAsync(string code, CancellationToken cancellationToken) =>
        string.IsNullOrEmpty(code) || code.Length > GuestSecret.MaxLength
            ? Task.FromResult(false)
            : locator.EnterAsync(Name, GuestSecret.Hash(code), cancellationToken);
}
