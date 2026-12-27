using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

internal static class GuestServicesErrors
{
    public static readonly Error RequestNotFound = Error.NotFound("guest-services.request_not_found", "The request was not found.");

    public static readonly Error RoomNotFound = Error.NotFound("guest-services.room_not_found", "The room was not found.");

    public static readonly Error ReservationNotFound = Error.NotFound("guest-services.reservation_not_found", "The reservation was not found.");

    public static readonly Error NoStayInRoom = Error.BusinessRule("guest-services.no_stay_in_room", "No guest is staying in this room.");

    public static readonly Error NotArriving = Error.BusinessRule(
        "guest-services.reservation_not_arriving", "An early check-in can only be requested for a confirmed reservation that has not arrived yet.");

    public static readonly Error InvalidTransition = Error.BusinessRule("guest-services.invalid_request_transition", "The request cannot change to this state now.");

    public static readonly Error StayNotInHouse = Error.Unauthorized("guest.access_ended", "Your guest access has ended.");

    public static readonly Error Concurrent = Error.Conflict("guest-services.request_changed", "The request was changed by someone else. Reload and try again.");

    /// <summary>S7 for the concierge (task 4.2): the stay's request limit is reached; the chat says "please contact reception".</summary>
    public static readonly Error TooManyRequests = Error.BusinessRule(TooManyRequestsCode, "Too many requests at once. Please try again later or contact reception.");

    /// <summary>Answered as 429 with <c>Retry-After</c> (there is no error category for it); the guest app shows its own text.</summary>
    public const string TooManyRequestsCode = "guest-services.too_many_requests";
}

/// <summary>
/// The property's routing (S6) and SLA (S1) for a category: its own row, else the catalogue default; a category without
/// any route goes to the front desk.
/// </summary>
internal sealed class RequestPolicies(GuestServicesDbContext db)
{
    public async Task<RequestDepartment> RouteAsync(PropertyId propertyId, RequestCategory category, CancellationToken cancellationToken)
    {
        var own = await db.Routes.AsNoTracking()
            .Where(route => route.PropertyId == propertyId && route.Category == category)
            .Select(route => (RequestDepartment?)route.Department)
            .SingleOrDefaultAsync(cancellationToken);
        return own ?? RequestCatalog.DefaultRoute(category) ?? RequestDepartment.FrontOffice;
    }

    public async Task<(int TargetMinutes, int Level2AfterMinutes)> SlaAsync(PropertyId propertyId, RequestCategory category, CancellationToken cancellationToken)
    {
        var own = await db.SlaPolicies.AsNoTracking().SingleOrDefaultAsync(policy => policy.PropertyId == propertyId && policy.Category == category, cancellationToken);
        return own is null
            ? (RequestCatalog.DefaultTargetMinutes(category), RequestCatalog.DefaultLevel2AfterMinutes)
            : (own.TargetMinutes, own.Level2AfterMinutes);
    }

    /// <summary>
    /// Whom an escalation level tells: level 1 the department's supervisors (who assign its work), level 2 the front office
    /// management (who handle guest recovery).
    /// </summary>
    public static string NotifyPermission(int level, RequestDepartment department) => level switch
    {
        1 => department switch
        {
            RequestDepartment.Housekeeping => Permissions.Housekeeping.TasksAssign,
            RequestDepartment.Maintenance => Permissions.WorkOrders.Assign,
            _ => Permissions.Stays.CheckIn,
        },
        _ => Permissions.Recovery.CasesManage,
    };
}

/// <summary>Realtime hints after a change (realtime.md §1): the staff queue and, for a guest's request, the guest's own stay.</summary>
internal sealed class RequestHints(IRealtimeNotifier notifier)
{
    public async Task ChangedAsync(ServiceRequest request, CancellationToken cancellationToken)
    {
        var data = new { requestId = request.Id };
        await notifier.NotifyDepartmentAsync(Department.GuestServices, new RealtimeMessage(GuestServicesMessageTypes.RequestsChanged, data), cancellationToken);
        if (request.StayId is { } stayId)
        {
            await notifier.NotifyStayAsync(stayId, new RealtimeMessage(GuestServicesMessageTypes.RequestsChanged, data), cancellationToken);
        }
    }

    public async Task PrivacyChangedAsync(Guid roomId, Guid? stayId, CancellationToken cancellationToken)
    {
        var data = new { roomId };
        await notifier.NotifyDepartmentAsync(Department.GuestServices, new RealtimeMessage(GuestServicesMessageTypes.PrivacyChanged, data), cancellationToken);
        if (stayId is { } stay)
        {
            await notifier.NotifyStayAsync(stay, new RealtimeMessage(GuestServicesMessageTypes.PrivacyChanged, data), cancellationToken);
        }
    }
}

/// <summary>Local time of the property.</summary>
internal static class PropertyTime
{
    /// <summary>
    /// The UTC instant of a local date and time in <paramref name="timeZoneId"/>. A time skipped by a daylight-saving change
    /// (e.g. 03:30 on a spring-forward night) is taken with the offset before the change, i.e. one hour later on the
    /// wall clock: never earlier than the guest asked for.
    /// </summary>
    public static DateTimeOffset ToUtc(DateOnly date, TimeOnly time, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        var offset = zone.IsInvalidTime(local) ? zone.GetUtcOffset(local.AddHours(-2)) : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}

/// <summary>Enum values from request text: only a member's name ("Towels"), never a number ("7") that <c>Enum.TryParse</c> would accept.</summary>
internal static class EnumText
{
    public static bool TryParse<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        return value is not null && Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal) && Enum.TryParse(value, out result);
    }

    public static bool IsName<TEnum>(string? value)
        where TEnum : struct, Enum => TryParse<TEnum>(value, out _);
}
