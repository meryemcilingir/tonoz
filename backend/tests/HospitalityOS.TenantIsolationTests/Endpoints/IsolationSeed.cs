using HospitalityOS.IntegrationTests;

namespace HospitalityOS.TenantIsolationTests.Endpoints;

/// <summary>
/// Tenants A and B for the endpoint suite (multi-tenancy.md §7). A's user holds every tenant role at organisation
/// scope, so authorization never stops a request before the code that must isolate the tenants. B has a staff user;
/// its ids and e-mail are the markers that must never appear in a response to A.
/// </summary>
internal sealed record IsolationSeed(SeededTenant A, SeededUser UserA, SeededTenant B, SeededUser UserB, SeededHotel HotelB, SeededRates RatesB, SeededReservation ReservationB, Guid StayB, (Guid FolioId, Guid EntryId) FolioB, Guid NightAuditB, Guid CleaningTaskB, (Guid WorkOrderId, Guid PeriodId) MaintenanceB, Guid NotificationB)
{
    private static readonly string[] _tenantRoles = ["OW", "GM", "FDM", "REC", "HKS", "HK", "MTS", "TEC", "FBM", "KIT", "SRV"];

    /// <summary>Values that identify B; none may appear in any answer given to A.</summary>
    public IReadOnlyList<string> ForeignMarkers =>
        [
            B.TenantId.ToString(), B.PropertyId.ToString(), UserB.UserId.ToString(), UserB.Email, HotelB.FloorId.ToString(),
            .. HotelB.RoomTypes.Select(type => type.Id.ToString()),
            .. HotelB.RoomTypes.SelectMany(type => type.RoomIds).Select(id => id.ToString()),
            RatesB.PolicyId.ToString(), RatesB.BasePlanId.ToString(), RatesB.DerivedPlanId.ToString(), ReservationB.Id.ToString(), ReservationB.LineId.ToString(), StayB.ToString(), FolioB.FolioId.ToString(), FolioB.EntryId.ToString(),
            NightAuditB.ToString(), CleaningTaskB.ToString(), MaintenanceB.WorkOrderId.ToString(), MaintenanceB.PeriodId.ToString(), NotificationB.ToString(),
            "seeded.guest@example.test",
            ServiceRequestB.ToString(), "Seeded request of tenant B",
            DiningB.OutletId.ToString(), DiningB.SectionId.ToString(), DiningB.StockItemId.ToString(), DiningB.MenuItemId.ToString(), DiningB.OrderId.ToString(), DiningB.TicketId.ToString(),
            "Seeded outlet of tenant B", "Seeded dish of tenant B", "Seeded stock of tenant B", "Seeded allergy of tenant B",
            LateChargeB.ToString(), "Seeded late charge of tenant B", PhotoB.ToString(), HandoverB.ToString(), "Seeded handover of tenant B",
            ConciergeB.KnowledgeEntryId.ToString(), ConciergeB.ConversationId.ToString(), ConciergeB.InvocationId.ToString(),
            "Seeded knowledge of tenant B", "Seeded answer of tenant B", "Seeded summary of tenant B",
            RecoveryB.CaseId.ToString(), RecoveryB.ActionId.ToString(), "Seeded credit of tenant B",
            AutomationB.RuleId.ToString(), AutomationB.ExecutionId.ToString(), AutomationSeed.RuleName, "Seeded message of tenant B",
        ];

    public static async Task<IsolationSeed> CreateAsync(PostgresFixture database, CancellationToken cancellationToken)
    {
        var a = await database.CreateTenantAsync(cancellationToken);
        var b = await database.CreateTenantAsync(cancellationToken);

        var userA = await database.CreateUserAsync(cancellationToken);
        await database.AddMembershipAsync(userA, a.TenantId, cancellationToken);
        foreach (var role in _tenantRoles)
        {
            await database.AssignRoleAsync(userA, a.TenantId, role, null, cancellationToken);
        }

        // A is a configured hotel too, so property-scoped features get past their configuration checks to the lookup
        // of B's resource that must fail. A also has a guest in house (task 3.1): guest endpoints run as A's guest.
        var hotelA = await database.SeedHotelAsync(a, cancellationToken);
        var todayA = RateSeed.LocalToday();
        var ratesA = await database.SeedRatesAsync(hotelA, todayA, todayA.AddDays(30), cancellationToken);
        var reservationA = await database.SeedReservationAsync(hotelA, ratesA, todayA, cancellationToken);
        var stayA = await database.SeedStayAsync(hotelA, reservationA, todayA, cancellationToken);
        var (_, guestSecretA) = await database.SeedGuestAccessTokenAsync(hotelA, stayA, cancellationToken);

        var userB = await database.CreateStaffAsync(b, "GM", cancellationToken);
        var hotelB = await database.SeedHotelAsync(b, cancellationToken);
        var today = RateSeed.LocalToday();
        var ratesB = await database.SeedRatesAsync(hotelB, today, today.AddDays(30), cancellationToken);
        var reservationB = await database.SeedReservationAsync(hotelB, ratesB, today.AddDays(1), cancellationToken);
        var stayB = await database.SeedStayAsync(hotelB, reservationB, today.AddDays(1), cancellationToken);
        var folioB = await database.SeedFolioAsync(hotelB, stayB, cancellationToken);
        var nightAuditB = await database.SeedNightAuditAsync(hotelB, today.AddDays(-1), cancellationToken);
        var cleaningTaskB = await database.SeedCleaningTaskAsync(hotelB, hotelB.RoomTypes[0].RoomIds[0], stayB, today, cancellationToken);
        var maintenanceB = await database.SeedMaintenanceAsync(hotelB, hotelB.RoomTypes[0].RoomIds[0], today.AddDays(5), cancellationToken);
        var notificationB = await database.SeedNotificationAsync(hotelB, userB.UserId, cancellationToken);
        var invitationB = await database.SeedInvitationAsync(hotelB, userB.UserId, cancellationToken);
        var guestB = await database.SeedGuestAsync(hotelB, cancellationToken);
        var serviceRequestB = await database.SeedServiceRequestAsync(hotelB, hotelB.RoomTypes[0].RoomIds[0], stayB, cancellationToken);
        var diningB = await database.SeedDiningAsync(hotelB, hotelB.RoomTypes[0].RoomIds[0], stayB, cancellationToken);
        var lateChargeB = await database.SeedLateChargeAsync(hotelB, stayB, folioB.FolioId, cancellationToken);
        var photoB = await database.SeedWorkOrderPhotoAsync(hotelB, maintenanceB.WorkOrderId, cancellationToken);
        var handoverB = await database.SeedHandoverAsync(hotelB, userB.UserId, cancellationToken);
        var conciergeB = await database.SeedConciergeAsync(hotelB, stayB, reservationB.Id, cancellationToken);
        var recoveryB = await database.SeedRecoveryAsync(hotelB, stayB, cancellationToken);
        var automationB = await database.SeedAutomationAsync(hotelB, userB.UserId, cancellationToken);
        return new IsolationSeed(a, userA, b, userB, hotelB, ratesB, reservationB, stayB, folioB, nightAuditB, cleaningTaskB, maintenanceB, notificationB)
        {
            GuestSecretA = guestSecretA,
            InvitationB = invitationB,
            GuestB = guestB,
            ServiceRequestB = serviceRequestB,
            DiningB = diningB,
            LateChargeB = lateChargeB,
            PhotoB = photoB,
            HandoverB = handoverB,
            ConciergeB = conciergeB,
            RecoveryB = recoveryB,
            AutomationB = automationB,
        };
    }

    /// <summary>B's pending invitation (task 3.8): resend and withdraw with its id must find nothing for A.</summary>
    public Guid InvitationB { get; init; }

    /// <summary>B's guest profile and one of its preferences (task 3.7).</summary>
    public (Guid GuestId, Guid PreferenceId) GuestB { get; init; }

    /// <summary>B's guest request (task 3.3): the queue actions with its id must find nothing for A.</summary>
    public Guid ServiceRequestB { get; init; }

    /// <summary>B's late charge (task 3.5, B7): settle and write-off with its id must find nothing for A.</summary>
    public Guid LateChargeB { get; init; }

    /// <summary>A photo of B's work order (owner, 2026-12-26): deleting it with its id must find nothing for A.</summary>
    public Guid PhotoB { get; init; }

    /// <summary>B's shift handover (task 3.9): reading or approving it with its id must find nothing for A.</summary>
    public Guid HandoverB { get; init; }

    /// <summary>B's automation rule and one of its executions (task 5.2).</summary>
    public SeededAutomation AutomationB { get; init; } = new(Guid.Empty, Guid.Empty);

    /// <summary>B's recovery case and a credit waiting for the GM (task 4.7).</summary>
    public SeededRecovery RecoveryB { get; init; } = new(Guid.Empty, Guid.Empty);

    /// <summary>B's knowledge entry, conversation and pending proposal (tasks 4.1–4.3).</summary>
    public SeededConcierge ConciergeB { get; init; } = new(Guid.Empty, Guid.Empty, Guid.Empty);

    /// <summary>B's outlet, menu, stock, order and kitchen ticket (task 3.4).</summary>
    public SeededDining DiningB { get; init; } = new(Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty);

    /// <summary>A's guest's access token (ADR-0022): guest-capability endpoints are called with the guest JWT exchanged for it.</summary>
    public string GuestSecretA { get; init; } = string.Empty;

    /// <summary>
    /// A demo sandbox that is not A's (task 2.10): its routes need the sandbox's demo token, which A's session does not
    /// carry, so they must answer 404. Set by the suite once the sandbox exists.
    /// </summary>
    public Guid DemoSandbox { get; set; } = Guid.CreateVersion7();

    /// <summary>
    /// B's resource for a route parameter, by name or — for <c>{id}</c> — by the resource segment before it.
    /// A new tenant resource with its own route parameter must be added here; until then the suite fails for it.
    /// </summary>
    public string? ForeignId(string parameter, string? resource) => (parameter.ToUpperInvariant(), resource?.ToUpperInvariant()) switch
    {
        ("TENANTID", _) or ("ID", "TENANTS") => B.TenantId.ToString(),
        ("SANDBOXID", _) => DemoSandbox.ToString(),
        ("PROPERTYID", _) or ("ID", "PROPERTIES") => B.PropertyId.ToString(),
        ("USERID", _) or ("ID", "USERS") => UserB.UserId.ToString(),
        ("FLOORID", _) or ("ID", "FLOORS") => HotelB.FloorId.ToString(),
        ("ROOMTYPEID", _) or ("ID", "ROOM-TYPES") => HotelB.RoomTypes[0].Id.ToString(),
        ("ROOMID", _) or ("ID", "ROOMS") => HotelB.RoomTypes[0].RoomIds[0].ToString(),
        ("RATEPLANID", _) or ("ID", "RATE-PLANS") => RatesB.BasePlanId.ToString(),
        ("CANCELLATIONPOLICYID", _) or ("ID", "CANCELLATION-POLICIES") => RatesB.PolicyId.ToString(),
        ("RESERVATIONID", _) or ("ID", "RESERVATIONS") => ReservationB.Id.ToString(),
        ("LINEID", _) or ("ID", "LINES") => ReservationB.LineId.ToString(),
        ("STAYID", _) or ("ID", "STAYS") => StayB.ToString(),
        ("FOLIOID", _) or ("ID", "FOLIOS") => FolioB.FolioId.ToString(),
        ("ENTRYID", _) or ("ID", "ENTRIES") => FolioB.EntryId.ToString(),
        ("ID", "NIGHT-AUDITS") => NightAuditB.ToString(),
        ("ID", "TASKS") => CleaningTaskB.ToString(),
        ("ID", "WORK-ORDERS") => MaintenanceB.WorkOrderId.ToString(),
        ("ID", "PERIODS") => MaintenanceB.PeriodId.ToString(),
        ("ID", "NOTIFICATIONS") => NotificationB.ToString(),
        ("ID", "INVITATIONS") => InvitationB.ToString(),
        ("ID", "GUESTS") => GuestB.GuestId.ToString(),
        ("PREFERENCEID", _) => GuestB.PreferenceId.ToString(),
        ("ID", "REQUESTS") => ServiceRequestB.ToString(),
        ("ID", "OUTLETS") => DiningB.OutletId.ToString(),
        ("ID", "MENU-ITEMS") => DiningB.MenuItemId.ToString(),
        ("ID", "STOCK-ITEMS") => DiningB.StockItemId.ToString(),
        ("ID", "ORDERS") => DiningB.OrderId.ToString(),
        ("ID", "TICKETS") => DiningB.TicketId.ToString(),
        ("ID", "LATE-CHARGES") => LateChargeB.ToString(),
        ("PHOTOID", _) => PhotoB.ToString(),
        ("ID", "HANDOVERS") => HandoverB.ToString(),
        ("ID", "KNOWLEDGE") => ConciergeB.KnowledgeEntryId.ToString(),
        ("ID", "TOOL-INVOCATIONS") or ("ID", "APPROVALS") => ConciergeB.InvocationId.ToString(),
        ("ID", "CONVERSATIONS") => ConciergeB.ConversationId.ToString(),
        ("ID", "CASES") => RecoveryB.CaseId.ToString(),
        ("ID", "CREDITS") => RecoveryB.ActionId.ToString(),
        ("ID", "RULES") => AutomationB.RuleId.ToString(),
        ("ID", "EXECUTIONS") => AutomationB.ExecutionId.ToString(),

        // Templates are code, not tenant data (ADR-0035 §10): a key nobody has must find nothing.
        ("KEY", "TEMPLATES") => "template-of-tenant-b",

        // Feature flags are code too (task 5.9): a key nobody has must find nothing.
        ("KEY", "FEATURE-FLAGS") => "feature-of-tenant-b",

        // Platform resource across tenants: A has no platform permission, so any id must be refused with 403.
        ("ID", "OUTBOX-MESSAGES") => B.TenantId.ToString(),
        _ => null,
    };

    /// <summary>B's id for a request body property (by name suffix), or null when the property is not a known reference.</summary>
    public Guid? ForeignBodyId(string property) => property switch
    {
        _ when property.EndsWith("TenantId", StringComparison.OrdinalIgnoreCase) => B.TenantId.Value,
        _ when property.EndsWith("PropertyId", StringComparison.OrdinalIgnoreCase) => B.PropertyId.Value,
        _ when property.EndsWith("UserId", StringComparison.OrdinalIgnoreCase) => UserB.UserId,
        _ when property.EndsWith("FloorId", StringComparison.OrdinalIgnoreCase) => HotelB.FloorId,
        _ when property.EndsWith("RoomTypeId", StringComparison.OrdinalIgnoreCase) => HotelB.RoomTypes[0].Id,
        _ when property.EndsWith("RoomId", StringComparison.OrdinalIgnoreCase) => HotelB.RoomTypes[0].RoomIds[0],
        _ when property.EndsWith("RatePlanId", StringComparison.OrdinalIgnoreCase) => RatesB.BasePlanId,
        _ when property.EndsWith("CancellationPolicyId", StringComparison.OrdinalIgnoreCase) => RatesB.PolicyId,
        _ when property.EndsWith("ReservationId", StringComparison.OrdinalIgnoreCase) => ReservationB.Id,
        _ when property.EndsWith("LineId", StringComparison.OrdinalIgnoreCase) => ReservationB.LineId,
        _ when property.EndsWith("StayId", StringComparison.OrdinalIgnoreCase) => StayB,
        _ when property.EndsWith("FolioId", StringComparison.OrdinalIgnoreCase) => FolioB.FolioId,
        _ when property.EndsWith("EntryId", StringComparison.OrdinalIgnoreCase) => FolioB.EntryId,
        _ when property.EndsWith("WorkOrderId", StringComparison.OrdinalIgnoreCase) => MaintenanceB.WorkOrderId,
        _ when property.EndsWith("OutletId", StringComparison.OrdinalIgnoreCase) => DiningB.OutletId,
        _ when property.EndsWith("SectionId", StringComparison.OrdinalIgnoreCase) => DiningB.SectionId,
        _ when property.EndsWith("StockItemId", StringComparison.OrdinalIgnoreCase) => DiningB.StockItemId,
        _ when property.EndsWith("MenuItemId", StringComparison.OrdinalIgnoreCase) => DiningB.MenuItemId,
        _ => null,
    };
}
