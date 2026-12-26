using System.Globalization;
using System.Text.Json;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// The scenarios' building blocks: what a guest, the front desk, housekeeping, the kitchen, the runner, F&amp;B and
/// maintenance do, each through the real endpoints as that actor. Every action answers a step outcome; a missing target
/// (no guest leaving today, no arrival with a room) is "skipped: …", so a smaller hotel still plays the scenario.
/// </summary>
internal static class HotelActions
{
    private const string Done = "skipped: nothing to do";

    // ---------- guests ----------

    public static async Task<string> GuestRequestAsync(ScenarioContext context, string guest, string category, string description, string note, string stepKey, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is not { } stay)
        {
            return "skipped: no guest";
        }

        var created = await context.PostAsync(guest, "/api/guest/requests", new { category, description, language = "en" }, stepKey, cancellationToken);
        if (created.IsSuccess)
        {
            context.Note(note, created.Body.GetProperty("id").GetGuid());
        }

        return $"{ScenarioContext.Outcome(created)} room {ScenarioContext.RoomNumber(stay)}";
    }

    public static async Task<string> GuestPrivacyAsync(ScenarioContext context, string guest, string state, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is not { } stay)
        {
            return "skipped: no guest";
        }

        var set = await context.PutAsync(guest, "/api/guest/privacy", new { state }, cancellationToken);
        return $"{ScenarioContext.Outcome(set)} room {ScenarioContext.RoomNumber(stay)}";
    }

    /// <summary>The guest orders one or two available dishes (chosen by the seed) from the first outlet.</summary>
    public static async Task<string> PlaceOrderAsync(ScenarioContext context, string guest, string note, string stepKey, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is null)
        {
            return "skipped: no guest";
        }

        var menu = await context.GetAsync(guest, "/api/guest/dining/menu?language=en", cancellationToken);
        if (!menu.IsSuccess || menu.Body.GetProperty("outlets").GetArrayLength() == 0)
        {
            return $"skipped: no menu ({ScenarioContext.Outcome(menu)})";
        }

        var outlet = menu.Body.GetProperty("outlets")[0];
        var dishes = outlet.GetProperty("sections").EnumerateArray()
            .SelectMany(section => section.GetProperty("items").EnumerateArray())
            .Where(item => item.GetProperty("available").GetBoolean())
            .OrderBy(item => item.GetProperty("name").GetString(), StringComparer.Ordinal)
            .ToList();
        if (dishes.Count == 0)
        {
            return "skipped: nothing available";
        }

        var lines = new List<object>();
        var count = Math.Min(dishes.Count, 1 + context.Random.Next(2));
        for (var i = 0; i < count; i++)
        {
            var index = context.Random.Next(dishes.Count);
            lines.Add(new { menuItemId = dishes[index].GetProperty("id").GetGuid(), quantity = 1, notes = (string?)null });
            dishes.RemoveAt(index);
        }

        var placed = await context.PostAsync(guest, "/api/guest/dining/orders", new { outletId = outlet.GetProperty("id").GetGuid(), lines, notes = (string?)null, language = "en" }, stepKey, cancellationToken);
        if (placed.IsSuccess)
        {
            context.Note(note, placed.Body.GetProperty("id").GetGuid());
        }

        return $"{ScenarioContext.Outcome(placed)} {count} dishes";
    }

    // ---------- front desk ----------

    /// <summary>Reception settles the folio by card and checks out the next departure of today (by room), noted as the <paramref name="number"/>-th.</summary>
    public static async Task<string> CheckOutDepartureAsync(ScenarioContext context, int number, string stepKey, CancellationToken cancellationToken)
    {
        var today = await context.BusinessDateAsync(cancellationToken);
        var departures = (await context.InHouseAsync(cancellationToken))
            .Where(stay => DateOnly.Parse(stay.GetProperty("expectedDeparture").GetString()!, CultureInfo.InvariantCulture) == today)
            .ToList();
        var guests = new List<string>();
        for (var i = 1; i <= ScenarioContext.DepartingGuests; i++)
        {
            guests.Add(await context.GuestRoomAsync(Actors.Departing(i), cancellationToken));
        }

        // The run's departing guests (D1…) leave later in their own scenario steps: reception takes the others, by room.
        if (departures.FirstOrDefault(stay => !guests.Contains(ScenarioContext.RoomNumber(stay))) is not { ValueKind: JsonValueKind.Object } stay)
        {
            return Done;
        }

        context.Note($"departure-{number}", ScenarioContext.RoomNumber(stay));
        return await CheckOutStayAsync(context, stay.GetProperty("id").GetGuid(), ScenarioContext.RoomNumber(stay), stepKey, cancellationToken);
    }

    /// <summary>The departing guest's stay is settled and checked out (their charges are on the folio first).</summary>
    public static async Task<string> CheckOutGuestAsync(ScenarioContext context, string guest, string stepKey, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is not { } stay)
        {
            return "skipped: no guest";
        }

        return await CheckOutStayAsync(context, stay.GetProperty("id").GetGuid(), ScenarioContext.RoomNumber(stay), stepKey, cancellationToken);
    }

    private static async Task<string> CheckOutStayAsync(ScenarioContext context, Guid stayId, string room, string stepKey, CancellationToken cancellationToken)
    {
        var folio = await context.GetAsync(Actors.Reception, $"/api/folios?stayId={stayId}", cancellationToken);
        if (!folio.IsSuccess)
        {
            return $"{ScenarioContext.Outcome(folio)} room {room}";
        }

        var balance = folio.Body.GetProperty("balance");
        var amount = balance.GetProperty("amount");
        if (decimal.Parse(amount.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture) > 0)
        {
            var paid = await context.PostAsync(
                Actors.Reception,
                $"/api/folios/{folio.Body.GetProperty("id").GetGuid()}/payments",
                new { amount = new { amount, currency = balance.GetProperty("currency").GetString() }, method = "Card", reference = (string?)null },
                stepKey + "/payment",
                cancellationToken);
            if (!paid.IsSuccess)
            {
                return $"{ScenarioContext.Outcome(paid)} payment room {room}";
            }
        }

        var checkedOut = await context.PostAsync(Actors.Reception, $"/api/stays/{stayId}/check-out", null, stepKey, cancellationToken);
        return $"{ScenarioContext.Outcome(checkedOut)} room {room}";
    }

    /// <summary>Today's confirmed arrivals that already have a room, by confirmation number.</summary>
    private static async Task<List<(JsonElement Reservation, JsonElement Line)>> ArrivalsWithRoomAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        var today = await context.BusinessDateAsync(cancellationToken);
        var arrivals = await context.GetAsync(Actors.Reception, $"/api/reservations?arrivalFrom={today:yyyy-MM-dd}&arrivalTo={today:yyyy-MM-dd}&status=Confirmed", cancellationToken);
        if (!arrivals.IsSuccess)
        {
            return [];
        }

        return [.. arrivals.Body.EnumerateArray()
            .OrderBy(reservation => reservation.GetProperty("confirmationNumber").GetString(), StringComparer.Ordinal)
            .SelectMany(reservation => reservation.GetProperty("lines").EnumerateArray()
                .Where(line => line.GetProperty("rooms").GetArrayLength() > 0)
                .Select(line => (reservation, line)))];
    }

    /// <summary>An arriving guest asks to check in early: reception records it, wanted about 90 minutes from now (hotel time).</summary>
    public static async Task<string> EarlyCheckInAsync(ScenarioContext context, int number, string stepKey, CancellationToken cancellationToken)
    {
        var arrivals = await ArrivalsWithRoomAsync(context, cancellationToken);
        if (number < 1 || number > arrivals.Count)
        {
            return Done;
        }

        var day = await context.GetAsync(Actors.Reception, "/api/business-day", cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(day.Body.GetProperty("timeZoneId").GetString()!);
        // 90 minutes after the scenario's start at the hotel, on the quarter hour (latest 23:45): always ahead of the run.
        var local = TimeZoneInfo.ConvertTime(context.StartedAt, zone).AddMinutes(90);
        var quarter = (local.Minute + 14) / 15 * 15;
        var wanted = local.Hour == 23 && quarter == 60 || local.Date > TimeZoneInfo.ConvertTime(context.StartedAt, zone).Date
            ? new TimeOnly(23, 45)
            : new TimeOnly(local.Hour, 0).AddMinutes(quarter);
        var reservation = arrivals[number - 1].Reservation;
        var created = await context.PostAsync(
            Actors.Reception,
            "/api/guest-services/requests",
            new { category = "EarlyCheckIn", description = "Arriving on an early flight.", reservationId = reservation.GetProperty("id").GetGuid(), requestedTime = wanted.ToString("HH:mm:ss", CultureInfo.InvariantCulture) },
            stepKey,
            cancellationToken);
        return ScenarioContext.Outcome(created);
    }

    /// <summary>Reception checks in the <paramref name="number"/>-th arrival with a room (refused when the room is not ready — that is the hotel's answer).</summary>
    public static async Task<string> CheckInArrivalAsync(ScenarioContext context, int number, string stepKey, CancellationToken cancellationToken)
    {
        var arrivals = await ArrivalsWithRoomAsync(context, cancellationToken);
        if (number < 1 || number > arrivals.Count)
        {
            return Done;
        }

        var (reservation, line) = arrivals[number - 1];
        var checkedIn = await context.PostAsync(
            Actors.Reception,
            "/api/stays",
            new { reservationId = reservation.GetProperty("id").GetGuid(), lineId = line.GetProperty("id").GetGuid(), overrideReason = (string?)null },
            stepKey,
            cancellationToken);
        return ScenarioContext.Outcome(checkedIn);
    }

    public static async Task<string> PrepareHandoverAsync(ScenarioContext context, string shift, string note, string stepKey, CancellationToken cancellationToken)
    {
        var prepared = await context.PostAsync(Actors.Reception, "/api/handovers", new { shift, note }, stepKey, cancellationToken);
        if (prepared.IsSuccess)
        {
            context.Note("handover", prepared.Body.GetProperty("id").GetGuid());
        }

        return ScenarioContext.Outcome(prepared);
    }

    public static async Task<string> ApproveHandoverAsync(ScenarioContext context, string stepKey, CancellationToken cancellationToken) =>
        context.Noted<Guid>("handover") is var handover && handover != Guid.Empty
            ? ScenarioContext.Outcome(await context.PostAsync(Actors.FrontOfficeManager, $"/api/handovers/{handover}/approval", null, stepKey, cancellationToken))
            : "skipped: no handover";

    /// <summary>Reception settles the guest's open late charge or credit by card.</summary>
    public static async Task<string> SettleLateChargeAsync(ScenarioContext context, string guest, string stepKey, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is not { } stay)
        {
            return "skipped: no guest";
        }

        var open = await ScenarioContext.EventuallyAsync(
            async () =>
            {
                var charges = await context.GetAsync(Actors.Reception, $"/api/late-charges?stayId={stay.GetProperty("id").GetGuid()}", cancellationToken);
                return charges.IsSuccess ? charges.Body.EnumerateArray().FirstOrDefault(charge => charge.GetProperty("status").GetString() == "Open") is { ValueKind: JsonValueKind.Object } charge ? charge : null : null;
            },
            cancellationToken);
        if (open is not { } charge)
        {
            return "skipped: no late charge";
        }

        var settled = await context.PostAsync(Actors.Reception, $"/api/late-charges/{charge.GetProperty("id").GetGuid()}/settlement", new { method = "Card", reference = (string?)null }, stepKey, cancellationToken);
        return $"{ScenarioContext.Outcome(settled)} {charge.GetProperty("kind").GetString()}";
    }

    // ---------- housekeeping ----------

    /// <summary>
    /// The housekeeper works on the open cleaning task of a noted room (a departure) or of a guest's request: claim and
    /// start, or complete. Waits for the task to appear (it comes from an event).
    /// </summary>
    public static async Task<string> CleanAsync(ScenarioContext context, string roomNote, string taskType, bool complete, CancellationToken cancellationToken)
    {
        if (context.Noted<string>(roomNote) is not { Length: > 0 } room)
        {
            return "skipped: no room";
        }

        var task = await ScenarioContext.EventuallyAsync(
            async () =>
            {
                var tasks = await context.GetAsync(Actors.HousekeepingSupervisor, "/api/housekeeping/tasks", cancellationToken);
                return tasks.IsSuccess
                    ? tasks.Body.EnumerateArray().FirstOrDefault(candidate => ScenarioContext.RoomNumber(candidate) == room && candidate.GetProperty("type").GetString() == taskType
                        && candidate.GetProperty("status").GetString() is "Open" or "Assigned" or "InProgress") is { ValueKind: JsonValueKind.Object } found ? found : null
                    : null;
            },
            cancellationToken);
        if (task is not { } open)
        {
            return $"skipped: no task room {room}";
        }

        var id = open.GetProperty("id").GetGuid();
        var status = open.GetProperty("status").GetString();
        if (!complete)
        {
            if (status == "Open")
            {
                var claimed = await context.PostAsync(Actors.Housekeeper, $"/api/housekeeping/tasks/{id}/claim", null, null, cancellationToken);
                if (!claimed.IsSuccess)
                {
                    return $"{ScenarioContext.Outcome(claimed)} claim room {room}";
                }
            }

            return status == "InProgress" ? $"200 room {room}" : $"{ScenarioContext.Outcome(await context.PostAsync(Actors.Housekeeper, $"/api/housekeeping/tasks/{id}/start", null, null, cancellationToken))} room {room}";
        }

        var completed = await context.PostAsync(Actors.Housekeeper, $"/api/housekeeping/tasks/{id}/completion", null, null, cancellationToken);
        if (completed.IsSuccess && completed.Body.GetProperty("awaitingInspection").GetBoolean())
        {
            context.Note(roomNote + "/inspect", id);
        }

        return $"{ScenarioContext.Outcome(completed)} room {room}";
    }

    /// <summary>The housekeeping supervisor inspects the room cleaned before (passed).</summary>
    public static async Task<string> InspectAsync(ScenarioContext context, string roomNote, CancellationToken cancellationToken)
    {
        if (context.Noted<Guid>(roomNote + "/inspect") is var task && task == Guid.Empty)
        {
            return "skipped: nothing to inspect";
        }

        var inspected = await context.PostAsync(Actors.HousekeepingSupervisor, $"/api/housekeeping/tasks/{task}/inspection", new { result = "Passed", notes = (string?)null }, null, cancellationToken);
        return $"{ScenarioContext.Outcome(inspected)} room {context.Noted<string>(roomNote)}";
    }

    /// <summary>Notes a guest's room under <paramref name="note"/> (so housekeeping can find the request's task).</summary>
    public static async Task NoteGuestRoomAsync(ScenarioContext context, string guest, string note, CancellationToken cancellationToken) =>
        context.Note(note, await context.GuestRoomAsync(guest, cancellationToken));

    // ---------- kitchen and runner ----------

    private static async Task<JsonElement?> OrderAsync(ScenarioContext context, Guid order, CancellationToken cancellationToken) =>
        await ScenarioContext.EventuallyAsync(
            async () =>
            {
                var orders = await context.GetAsync(Actors.Kitchen, "/api/dining/orders?open=true", cancellationToken);
                return orders.IsSuccess ? orders.Body.EnumerateArray().FirstOrDefault(candidate => candidate.GetProperty("id").GetGuid() == order) is { ValueKind: JsonValueKind.Object } found ? found : null : null;
            },
            cancellationToken);

    /// <summary>The kitchen moves a noted order on: accept, start or finish its tickets, or reject it.</summary>
    public static async Task<string> KitchenAsync(ScenarioContext context, string note, string action, CancellationToken cancellationToken)
    {
        if (context.Noted<Guid>(note) is var order && order == Guid.Empty)
        {
            return "skipped: no order";
        }

        switch (action)
        {
            case "accept":
            case "reject":
                if (await OrderAsync(context, order, cancellationToken) is null)
                {
                    return "skipped: order not open";
                }

                var path = action == "accept" ? "acceptance" : "rejection";
                return ScenarioContext.Outcome(await context.PostAsync(Actors.Kitchen, $"/api/dining/orders/{order}/{path}", null, null, cancellationToken));
            default:
                if (await OrderAsync(context, order, cancellationToken) is not { } open)
                {
                    return "skipped: order not open";
                }

                var outcomes = new List<string>();
                foreach (var ticket in open.GetProperty("tickets").EnumerateArray().OrderBy(ticket => ticket.GetProperty("station").GetString(), StringComparer.Ordinal))
                {
                    var step = action == "start" ? "start" : "ready";
                    outcomes.Add(ScenarioContext.Outcome(await context.PostAsync(Actors.Kitchen, $"/api/dining/tickets/{ticket.GetProperty("id").GetGuid()}/{step}", null, null, cancellationToken)));
                }

                return string.Join(", ", outcomes);
        }
    }

    public static async Task<string> RunnerAsync(ScenarioContext context, string note, string action, CancellationToken cancellationToken)
    {
        if (context.Noted<Guid>(note) is var order && order == Guid.Empty)
        {
            return "skipped: no order";
        }

        var path = action == "pickup" ? "pickup" : "delivery";
        return ScenarioContext.Outcome(await context.PostAsync(Actors.Runner, $"/api/dining/orders/{order}/{path}", null, null, cancellationToken));
    }

    /// <summary>The F&amp;B manager cancels a delivered order after a complaint (the charge is reversed, or credited late after check-out).</summary>
    public static async Task<string> CancelDeliveredAsync(ScenarioContext context, string note, string reason, string stepKey, CancellationToken cancellationToken) =>
        context.Noted<Guid>(note) is var order && order != Guid.Empty
            ? ScenarioContext.Outcome(await context.PostAsync(Actors.FoodAndBeverageManager, $"/api/dining/orders/{order}/delivered-cancellation", new { reason }, stepKey, cancellationToken))
            : "skipped: no order";

    /// <summary>Waits until the delivered order's charge is on the guest's folio (it is posted from an event).</summary>
    public static async Task<string> WaitForChargeAsync(ScenarioContext context, string guest, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is not { } stay)
        {
            return "skipped: no guest";
        }

        var charged = await ScenarioContext.EventuallyAsync(
            async () =>
            {
                var folio = await context.GetAsync(Actors.Reception, $"/api/folios?stayId={stay.GetProperty("id").GetGuid()}", cancellationToken);
                return folio.IsSuccess && folio.Body.GetProperty("entries").EnumerateArray().Any(entry => entry.TryGetProperty("category", out var category) && category.GetString() == "FoodAndBeverage")
                    ? folio.Body
                    : null;
            },
            cancellationToken);
        return charged is null ? "skipped: no charge" : "200 charged";
    }

    // ---------- maintenance ----------

    /// <summary>The maintenance supervisor assigns the oldest open work order of the guest's room to the technician.</summary>
    public static async Task<string> AssignWorkOrderAsync(ScenarioContext context, string guest, CancellationToken cancellationToken)
    {
        var room = await context.GuestRoomAsync(guest, cancellationToken);
        var workOrder = await ScenarioContext.EventuallyAsync(
            async () =>
            {
                var orders = await context.GetAsync(Actors.MaintenanceSupervisor, "/api/work-orders", cancellationToken);
                return orders.IsSuccess
                    ? orders.Body.EnumerateArray()
                        .Where(order => ScenarioContext.RoomNumber(order) == room && order.GetProperty("status").GetString() == "Open")
                        .OrderBy(order => order.GetProperty("createdAt").GetDateTimeOffset())
                        .FirstOrDefault() is { ValueKind: JsonValueKind.Object } found ? found : null
                    : null;
            },
            cancellationToken);
        if (workOrder is not { } open || await context.Actors.UserIdAsync(Actors.Technician, cancellationToken) is not { } technician)
        {
            return $"skipped: no work order room {room}";
        }

        var id = open.GetProperty("id").GetGuid();
        context.Note($"work-order/{guest}", id);
        var assigned = await context.PutAsync(Actors.MaintenanceSupervisor, $"/api/work-orders/{id}/assignee", new { assigneeId = technician }, cancellationToken);
        return $"{ScenarioContext.Outcome(assigned)} room {room}";
    }

    public static async Task<string> TechnicianAsync(ScenarioContext context, string guest, string action, CancellationToken cancellationToken)
    {
        if (context.Noted<Guid>($"work-order/{guest}") is var id && id == Guid.Empty)
        {
            return "skipped: no work order";
        }

        var path = action == "start" ? "start" : "completion";
        return ScenarioContext.Outcome(await context.PostAsync(Actors.Technician, $"/api/work-orders/{id}/{path}", null, null, cancellationToken));
    }
}
