namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>Realtime message types of GuestServices (realtime.md §3). Hints only: screens reload through the API.</summary>
public static class GuestServicesMessageTypes
{
    /// <summary>To the guest services group (staff with <c>requests.manage</c>) and to the stay group of the guest.</summary>
    public const string RequestsChanged = "guest-services.requests-changed";

    /// <summary>To the stay group of the guest: the room's privacy (DND/MUR) changed.</summary>
    public const string PrivacyChanged = "guest-services.privacy-changed";
}
