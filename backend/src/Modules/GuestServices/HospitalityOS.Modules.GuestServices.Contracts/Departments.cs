namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>Where a request is routed (S6). Values of <c>Department</c> in the events.</summary>
public static class RequestDepartments
{
    public const string Housekeeping = "Housekeeping";
    public const string Maintenance = "Maintenance";
    public const string FrontOffice = "FrontOffice";
}

/// <summary>Request categories that other modules react to specially (events carry the category as text).</summary>
public static class RequestCategoryCodes
{
    /// <summary>An early check-in for an arriving reservation (task 3.3): Housekeeping raises the room's priority.</summary>
    public const string EarlyCheckIn = "EarlyCheckIn";

    public const string Towels = "Towels";

    public const string Amenities = "Amenities";

    /// <summary>Categories whose task only brings something to the room: no cleaning, the room's cleanliness stays (H2 note).</summary>
    public static bool IsDelivery(string category) => category is Towels or Amenities;
}

/// <summary>Values of the privacy dimension (ADR-0005): <c>None</c>, <c>DoNotDisturb</c>, <c>MakeUpRoom</c>.</summary>
public static class RoomPrivacyStates
{
    public const string None = "None";
    public const string DoNotDisturb = "DoNotDisturb";
    public const string MakeUpRoom = "MakeUpRoom";
}
