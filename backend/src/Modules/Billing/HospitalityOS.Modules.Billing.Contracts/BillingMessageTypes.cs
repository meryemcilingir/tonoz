namespace HospitalityOS.Modules.Billing.Contracts;

/// <summary>Realtime message types of Billing (realtime.md §3). Hints only: screens reload through the API.</summary>
public static class BillingMessageTypes
{
    /// <summary>To the stay group (the guest's bill) and the property group (the stay page's folio): an entry was posted.</summary>
    public const string FolioChanged = "billing.folio-changed";

    /// <summary>To the property group: the late charges list changed (recorded or resolved).</summary>
    public const string LateChargesChanged = "billing.late-charges-changed";
}
