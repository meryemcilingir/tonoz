namespace HospitalityOS.BuildingBlocks.Authorization;

/// <summary>
/// The fixed capabilities of a guest (security-and-authorization.md §5, ADR-0022). A guest is not an RBAC user: every
/// valid guest access token grants all of them for its own stay only. Guest endpoints declare exactly one, the way staff
/// endpoints declare a permission, so a staff permission can never be required of — or granted to — a guest.
/// </summary>
public static class GuestCapabilities
{
    public const string StayView = "guest.stay.view";
    public const string FolioViewSummary = "guest.folio.view-summary";
    public const string OrdersCreate = "guest.orders.create";
    public const string RequestsCreate = "guest.requests.create";
    public const string RequestsView = "guest.requests.view";
    public const string PrivacySet = "guest.privacy.set";
    public const string ConciergeChat = "guest.concierge.chat";
    public const string PreferencesManage = "guest.preferences.manage";
    public const string ConsentsManage = "guest.consents.manage";

    /// <summary>Every capability above.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        StayView, FolioViewSummary, OrdersCreate, RequestsCreate, RequestsView, PrivacySet, ConciergeChat, PreferencesManage, ConsentsManage,
    };
}
