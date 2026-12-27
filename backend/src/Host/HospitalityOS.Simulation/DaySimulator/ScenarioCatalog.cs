using static HospitalityOS.Simulation.DaySimulator.ConciergeActions;
using static HospitalityOS.Simulation.DaySimulator.HotelActions;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// The Hotel Day Simulator's scenarios (task 3.11, demo-and-simulation.md §6): scripted stretches of a hotel day that use
/// the v0.2 features — guest requests with SLA and escalation, room service with folio charges, Do not disturb and Make up
/// my room, late charges and the shift handover. Times are minutes after the scenario's start on the hotel's virtual
/// clock; the seed decides which guests act. Step keys double as the staff app's translation keys
/// (<c>demo.simulation.steps.&lt;key&gt;</c>).
/// </summary>
public static class ScenarioCatalog
{
    public const int DefaultSeed = 2026;

    public const string BusyMorning = "busy-morning";
    public const string RoomServiceEvening = "room-service-evening";
    public const string BrokenAc = "broken-ac";
    public const string ConciergeAtWork = "concierge-at-work";

    public static IReadOnlyList<Scenario> All { get; } = [BuildBusyMorning(), BuildRoomServiceEvening(), BuildBrokenAc(), BuildConciergeAtWork()];

    public static Scenario? Find(string? key) => All.FirstOrDefault(scenario => string.Equals(scenario.Key, key, StringComparison.Ordinal));

    private static ScenarioStep At(int minute, string key, string actor, string description, Func<ScenarioContext, CancellationToken, Task<string>> run) =>
        new(TimeSpan.FromMinutes(minute), key, actor, description, run);

    /// <summary>Departures, a cleaning rush, towels, Do not disturb, an early check-in, arrivals, the morning handover.</summary>
    private static Scenario BuildBusyMorning()
    {
        var g1 = Actors.Guest(1);
        var g2 = Actors.Guest(2);
        var g3 = Actors.Guest(3);
        return new Scenario(BusyMorning, [
            At(0, "check-out-1", Actors.Reception, "The first guest leaving today settles the bill and checks out.", (c, t) => CheckOutDepartureAsync(c, 1, "bm/check-out-1", t)),
            At(5, "towels", g1, "A guest asks for fresh towels in the guest app.", async (c, t) =>
            {
                await NoteGuestRoomAsync(c, g1, "towels-room", t);
                return await GuestRequestAsync(c, g1, "Towels", "Two bath towels, please.", "towels", "bm/towels", t);
            }),
            At(10, "check-out-2", Actors.Reception, "A second departure checks out.", (c, t) => CheckOutDepartureAsync(c, 2, "bm/check-out-2", t)),
            At(12, "dnd-on", g2, "A guest switches on Do not disturb.", (c, t) => GuestPrivacyAsync(c, g2, "DoNotDisturb", t)),
            At(15, "clean-1-start", Actors.Housekeeper, "Housekeeping starts the first room that was vacated.", (c, t) => CleanAsync(c, "departure-1", "Departure", complete: false, t)),
            At(20, "early-check-in", Actors.Reception, "An arriving guest asks to check in early; their room moves up the cleaning list.", (c, t) => EarlyCheckInAsync(c, 1, "bm/early-check-in", t)),
            At(25, "towels-start", Actors.Housekeeper, "The housekeeper takes the towels to the room.", (c, t) => CleanAsync(c, "towels-room", "Request", complete: false, t)),
            At(30, "towels-done", Actors.Housekeeper, "Towels delivered: the guest sees the request done.", (c, t) => CleanAsync(c, "towels-room", "Request", complete: true, t)),
            At(35, "check-out-3", Actors.Reception, "A third departure checks out.", (c, t) => CheckOutDepartureAsync(c, 3, "bm/check-out-3", t)),
            At(40, "clean-1-done", Actors.Housekeeper, "The first vacated room is clean.", (c, t) => CleanAsync(c, "departure-1", "Departure", complete: true, t)),
            At(45, "inspect-1", Actors.HousekeepingSupervisor, "The supervisor inspects it.", (c, t) => InspectAsync(c, "departure-1", t)),
            At(55, "mur", g3, "A guest asks for their room to be made up.", (c, t) => GuestPrivacyAsync(c, g3, "MakeUpRoom", t)),
            At(60, "check-in-1", Actors.Reception, "The first arrival with a room checks in.", (c, t) => CheckInArrivalAsync(c, 1, "bm/check-in-1", t)),
            At(75, "clean-2-start", Actors.Housekeeper, "Housekeeping starts the second vacated room.", (c, t) => CleanAsync(c, "departure-2", "Departure", complete: false, t)),
            At(90, "clean-2-done", Actors.Housekeeper, "The second room is clean.", (c, t) => CleanAsync(c, "departure-2", "Departure", complete: true, t)),
            At(95, "inspect-2", Actors.HousekeepingSupervisor, "The supervisor inspects it.", (c, t) => InspectAsync(c, "departure-2", t)),
            At(105, "check-in-2", Actors.Reception, "The second arrival with a room checks in.", (c, t) => CheckInArrivalAsync(c, 2, "bm/check-in-2", t)),
            At(120, "dnd-off", g2, "The guest switches Do not disturb off again.", (c, t) => GuestPrivacyAsync(c, g2, "None", t)),
            At(150, "handover", Actors.Reception, "Reception hands the morning over with what is still open.", (c, t) => PrepareHandoverAsync(c, "Morning", "Busy morning: departures done, two arrivals in, see the open items.", "bm/handover", t)),
            At(165, "handover-approved", Actors.FrontOfficeManager, "The front office manager approves the handover.", (c, t) => ApproveHandoverAsync(c, "bm/handover-approved", t)),
        ]);
    }

    /// <summary>Orders through the kitchen and the runner to the bill, a rejected order, a complaint after check-out (late credit).</summary>
    private static Scenario BuildRoomServiceEvening()
    {
        var g1 = Actors.Guest(1);
        var g2 = Actors.Guest(2);
        var g3 = Actors.Guest(3);
        var d1 = Actors.Departing(1);
        return new Scenario(RoomServiceEvening, [
            At(0, "order-1", g1, "A guest orders dinner in the guest app.", (c, t) => PlaceOrderAsync(c, g1, "order-1", "rs/order-1", t)),
            At(4, "accept-1", Actors.Kitchen, "The kitchen accepts it.", (c, t) => KitchenAsync(c, "order-1", "accept", t)),
            At(8, "order-2", g2, "Another guest orders.", (c, t) => PlaceOrderAsync(c, g2, "order-2", "rs/order-2", t)),
            At(10, "cook-1", Actors.Kitchen, "The kitchen starts cooking the first order.", (c, t) => KitchenAsync(c, "order-1", "start", t)),
            At(14, "accept-2", Actors.Kitchen, "The kitchen accepts the second order.", (c, t) => KitchenAsync(c, "order-2", "accept", t)),
            At(22, "ready-1", Actors.Kitchen, "The first order is ready.", (c, t) => KitchenAsync(c, "order-1", "ready", t)),
            At(25, "pickup-1", Actors.Runner, "The runner picks it up.", (c, t) => RunnerAsync(c, "order-1", "pickup", t)),
            At(32, "deliver-1", Actors.Runner, "Delivered to the room: the charge appears on the guest's bill.", (c, t) => RunnerAsync(c, "order-1", "deliver", t)),
            At(35, "cook-2", Actors.Kitchen, "The kitchen cooks the second order.", (c, t) => KitchenAsync(c, "order-2", "start", t)),
            At(48, "ready-2", Actors.Kitchen, "The second order is ready.", (c, t) => KitchenAsync(c, "order-2", "ready", t)),
            At(50, "pickup-2", Actors.Runner, "The runner picks it up.", (c, t) => RunnerAsync(c, "order-2", "pickup", t)),
            At(58, "deliver-2", Actors.Runner, "Delivered and charged to the room.", (c, t) => RunnerAsync(c, "order-2", "deliver", t)),
            At(65, "order-3", g3, "A third guest orders late.", (c, t) => PlaceOrderAsync(c, g3, "order-3", "rs/order-3", t)),
            At(70, "reject-3", Actors.Kitchen, "The kitchen is closing that station and rejects it; the stock goes back.", (c, t) => KitchenAsync(c, "order-3", "reject", t)),
            At(80, "amenities", g1, "A guest asks for an extra pillow.", async (c, t) =>
            {
                await NoteGuestRoomAsync(c, g1, "amenities-room", t);
                return await GuestRequestAsync(c, g1, "Amenities", "One more pillow, please.", "amenities", "rs/amenities", t);
            }),
            At(90, "amenities-start", Actors.Housekeeper, "The evening housekeeper takes it up.", (c, t) => CleanAsync(c, "amenities-room", "Request", complete: false, t)),
            At(95, "amenities-done", Actors.Housekeeper, "The pillow is in the room.", (c, t) => CleanAsync(c, "amenities-room", "Request", complete: true, t)),
            At(100, "order-4", d1, "A guest leaving tonight orders a last meal.", (c, t) => PlaceOrderAsync(c, d1, "order-4", "rs/order-4", t)),
            At(103, "accept-4", Actors.Kitchen, "The kitchen accepts it.", (c, t) => KitchenAsync(c, "order-4", "accept", t)),
            At(106, "cook-4", Actors.Kitchen, "Cooking.", (c, t) => KitchenAsync(c, "order-4", "start", t)),
            At(115, "ready-4", Actors.Kitchen, "Ready.", (c, t) => KitchenAsync(c, "order-4", "ready", t)),
            At(117, "pickup-4", Actors.Runner, "Picked up.", (c, t) => RunnerAsync(c, "order-4", "pickup", t)),
            At(122, "deliver-4", Actors.Runner, "Delivered and charged.", async (c, t) =>
            {
                var delivered = await RunnerAsync(c, "order-4", "deliver", t);
                return $"{delivered}, {await WaitForChargeAsync(c, d1, t)}";
            }),
            At(130, "check-out-4", Actors.Reception, "The guest pays and checks out.", (c, t) => CheckOutGuestAsync(c, d1, "rs/check-out-4", t)),
            At(140, "complaint-4", Actors.FoodAndBeverageManager, "They call: the food was cold. The F&B manager cancels the delivered order; after check-out it becomes a late credit.", (c, t) => CancelDeliveredAsync(c, "order-4", "Guest called: the food arrived cold.", "rs/complaint-4", t)),
            At(150, "late-credit", Actors.Reception, "Reception refunds the late credit to the card.", (c, t) => SettleLateChargeAsync(c, d1, "rs/late-credit", t)),
            At(170, "handover", Actors.Reception, "Reception hands the evening over.", (c, t) => PrepareHandoverAsync(c, "Evening", "Room service evening: one complaint refunded, see the open items.", "rs/handover", t)),
            At(180, "handover-approved", Actors.FrontOfficeManager, "The front office manager approves it.", (c, t) => ApproveHandoverAsync(c, "rs/handover-approved", t)),
        ]);
    }

    /// <summary>A broken air conditioner: a maintenance request, its SLA running out, a repeat complaint, the repair.</summary>
    private static Scenario BuildBrokenAc()
    {
        var g1 = Actors.Guest(1);
        return new Scenario(BrokenAc, [
            At(0, "ac-report", g1, "A guest reports that the air conditioning does not work; a work order is opened.", (c, t) => GuestRequestAsync(c, g1, "MaintenanceIssue", "The air conditioning is not working.", "ac-1", "ac/report", t)),
            At(45, "ac-repeat", g1, "Nobody came yet — the request is past its SLA and escalated. The guest complains again.", (c, t) => GuestRequestAsync(c, g1, "MaintenanceIssue", "Still no cooling, the room is very warm.", "ac-2", "ac/repeat", t)),
            At(50, "ac-assign", Actors.MaintenanceSupervisor, "The maintenance supervisor sends the technician.", (c, t) => AssignWorkOrderAsync(c, g1, t)),
            At(55, "ac-start", Actors.Technician, "The technician starts the repair.", (c, t) => TechnicianAsync(c, g1, "start", t)),
            At(80, "ac-fixed", Actors.Technician, "Repaired: the work order and the guest's request are completed.", (c, t) => TechnicianAsync(c, g1, "complete", t)),
            At(85, "ac-assign-2", Actors.MaintenanceSupervisor, "The repeat complaint's work order goes to the technician too.", (c, t) => AssignWorkOrderAsync(c, g1, t)),
            At(88, "ac-start-2", Actors.Technician, "The technician checks the room again.", (c, t) => TechnicianAsync(c, g1, "start", t)),
            At(95, "ac-fixed-2", Actors.Technician, "All good: the second work order is closed.", (c, t) => TechnicianAsync(c, g1, "complete", t)),
            At(110, "handover", Actors.Reception, "Reception notes the incident in the handover.", (c, t) => PrepareHandoverAsync(c, "Evening", "Air conditioning repaired after a repeat complaint; follow up with the guest.", "ac/handover", t)),
            At(120, "handover-approved", Actors.FrontOfficeManager, "The front office manager approves it.", (c, t) => ApproveHandoverAsync(c, "ac/handover-approved", t)),
        ]);
    }

    /// <summary>
    /// The AI concierge (task 4.8, ADR-0033): guests allow AI processing, ask about the hotel, order room service and ask
    /// for towels in the chat — each carried out only after the guest's tap on Confirm —, one asks something the hotel's
    /// information does not answer and is passed to reception, one without consent sees the opt-in card and nothing is sent.
    /// </summary>
    private static Scenario BuildConciergeAtWork()
    {
        var g1 = Actors.Guest(1);
        var g2 = Actors.Guest(2);
        var g3 = Actors.Guest(3);
        return new Scenario(ConciergeAtWork, [
            At(0, "consent-1", g1, "A guest allows AI assistance for the concierge chat.", (c, t) => GuestConsentAsync(c, g1, true, t)),
            At(1, "ask-breakfast", g1, "They ask when breakfast is served; the concierge answers from the hotel's information.", (c, t) => ChatAsync(c, g1, "When is breakfast served?", "en", t)),
            At(4, "chat-order", g1, "They order dinner in the chat; the concierge shows the hotel's prices and the room on a card.", (c, t) => ChatOrderAsync(c, g1, t)),
            At(5, "confirm-order", g1, "Only the guest's tap on Confirm sends the order to the kitchen.", (c, t) => ConfirmAsync(c, g1, "place_room_service_order", "chat-order", "ca/confirm-order", t)),
            At(8, "accept", Actors.Kitchen, "The kitchen accepts the chat order.", (c, t) => KitchenAsync(c, "chat-order", "accept", t)),
            At(10, "consent-2", g2, "A second guest allows AI assistance.", (c, t) => GuestConsentAsync(c, g2, true, t)),
            At(11, "chat-towels", g2, "They ask the concierge for towels in Turkish.", async (c, t) =>
            {
                await NoteGuestRoomAsync(c, g2, "towels-room", t);
                return await ChatAsync(c, g2, "İki havlu daha lütfen", "tr", t);
            }),
            At(12, "confirm-towels", g2, "They confirm; the request goes to housekeeping.", (c, t) => ConfirmAsync(c, g2, "create_service_request", null, "ca/confirm-towels", t)),
            At(14, "cook", Actors.Kitchen, "The kitchen cooks.", (c, t) => KitchenAsync(c, "chat-order", "start", t)),
            At(18, "towels-start", Actors.Housekeeper, "The housekeeper takes the towels up.", (c, t) => CleanAsync(c, "towels-room", "Request", complete: false, t)),
            At(22, "towels-done", Actors.Housekeeper, "Towels delivered; the guest sees the request done.", (c, t) => CleanAsync(c, "towels-room", "Request", complete: true, t)),
            At(24, "ask-unknown", g2, "They ask about something the hotel's information does not cover; the concierge says so and offers reception.", (c, t) => ChatAsync(c, g2, "Is there a casino in the hotel?", "en", t)),
            At(25, "handover", g2, "They pass the question to reception; the front desk is notified.", (c, t) => ConfirmAsync(c, g2, "handover_to_reception", null, "ca/handover", t)),
            At(28, "ready", Actors.Kitchen, "The chat order is ready.", (c, t) => KitchenAsync(c, "chat-order", "ready", t)),
            At(30, "pickup", Actors.Runner, "The runner picks it up.", (c, t) => RunnerAsync(c, "chat-order", "pickup", t)),
            At(36, "deliver", Actors.Runner, "Delivered: the room is charged with the price the guest confirmed.", (c, t) => RunnerAsync(c, "chat-order", "deliver", t)),
            At(40, "no-consent", g3, "A guest who has not allowed AI assistance writes to the concierge: the opt-in card appears and nothing is sent to any AI.", (c, t) => ChatAsync(c, g3, "Can I have a late check-out?", "en", t)),
            At(42, "dnd", g1, "The first guest asks the concierge not to be disturbed and confirms.", async (c, t) =>
            {
                var asked = await ChatAsync(c, g1, "Please do not disturb us now.", "en", t);
                return $"{asked}, {await ConfirmAsync(c, g1, "set_privacy_status", null, "ca/dnd", t)}";
            }),
        ]);
    }
}
