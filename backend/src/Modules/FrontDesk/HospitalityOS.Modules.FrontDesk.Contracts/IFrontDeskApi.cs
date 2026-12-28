namespace HospitalityOS.Modules.FrontDesk.Contracts;

/// <summary>
/// FrontDesk queries for other modules (modules.md §3: GuestServices → FrontDesk, active stay lookup; task 3.3). Every
/// call runs in the caller's tenant and property context under RLS and answers only for the current property.
/// </summary>
public interface IFrontDeskApi
{
    /// <summary>The stay when it is in house in the current property, else <see langword="null"/>.</summary>
    Task<InHouseStayInfo?> GetInHouseStayAsync(Guid stayId, CancellationToken cancellationToken);

    /// <summary>The stay in house in <paramref name="roomId"/> of the current property, else <see langword="null"/>.</summary>
    Task<InHouseStayInfo?> FindInHouseStayInRoomAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>Every in-house stay of the current property (task 5.9a: the Insights rebuild, a maintenance job).</summary>
    Task<IReadOnlyList<InHouseStayInfo>> ListInHouseStaysAsync(CancellationToken cancellationToken);

    /// <summary>FrontDesk's business date of the current property (the property's local date before the first night audit).</summary>
    Task<DateOnly?> GetBusinessDateAsync(CancellationToken cancellationToken);
}

/// <summary>An in-house stay: no guest data, only where and when.</summary>
public sealed record InHouseStayInfo(Guid StayId, Guid RoomId, Guid ReservationId, Guid LineId, DateOnly Arrival, DateOnly ExpectedDeparture, bool Vip = false);
