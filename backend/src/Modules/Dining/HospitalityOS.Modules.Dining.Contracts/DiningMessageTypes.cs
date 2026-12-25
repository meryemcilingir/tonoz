namespace HospitalityOS.Modules.Dining.Contracts;

/// <summary>Realtime message types of Dining (realtime.md §3). Hints only: screens reload through the API.</summary>
public static class DiningMessageTypes
{
    /// <summary>To the dining group (<c>orders.view</c>: kitchen display, runners) and to the stay group of the order's guest.</summary>
    public const string OrdersChanged = "dining.orders-changed";

    /// <summary>To the stay group: the menu changed (an item became unavailable or sold out).</summary>
    public const string MenuChanged = "dining.menu-changed";
}
