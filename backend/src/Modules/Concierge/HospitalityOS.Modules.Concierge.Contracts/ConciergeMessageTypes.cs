namespace HospitalityOS.Modules.Concierge.Contracts;

/// <summary>Realtime message types of the Concierge (realtime.md §3). Hints only: the guest app reloads its chat through the API.</summary>
public static class ConciergeMessageTypes
{
    /// <summary>To the stay group (task 4.8): an outcome or reception's decision changed the guest's chat.</summary>
    public const string ChatChanged = "concierge.chat-changed";
}
