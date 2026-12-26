# Domain Entities and Relationships

Every tenant-scoped entity has `TenantId`; property-scoped entities also have `PropertyId` (omitted below). Only key fields are listed; module docs hold full detail. **Bold** = aggregate root.

## Platform
- **Tenant** (Id, Name, Plan, Status, IsDemo, DemoExpiresAt, TemplateSourceId?)
- **Property** (Id, TenantId, Name, Status) — registry entry; settings live in PropertySetup
- **FeatureFlag** (Key, Scope: Global/Tenant/Property, ScopeId?, Value)
- **DemoSandbox** (TenantId, SiblingTenantId, CreatedByIpHash, CreatedAt, ExpiresAt, LastActivityAt)

Tenant 1—N Property.

## Identity
- **User** (Id, Email, DisplayName, Locale, Status)
- Membership (UserId, TenantId, Status)
- **Role** (Id, TenantId?, Name, IsSystemTemplate, Permissions[]) — system templates are code (`SystemRoleTemplates`, keyed by role code) until custom roles (v1.0)
- RoleAssignment (UserId, TenantId, RoleCode, ScopeType: Organization/Property, ScopeId)
- **UserSession** (Id = `sid`, UserId, SelectedTenantId?, SelectedPropertyId?, CreatedAt, RevokedAt?, RevocationReason?) — global, ADR-0013
- RefreshToken (SessionId, TokenHash, CreatedAt, ExpiresAt, UsedAt?) — global, single use
- **Invitation** (TenantId, PropertyId, Email, RoleCode, ScopeType, ScopeId, Language, TokenHash, InvitedBy, CreatedAt, ExpiresAt, Status: Pending/Accepted/Revoked/Replaced, AcceptedBy?, EmailStatus: Queued/Sent/Failed) — tenant, RLS, task 3.8 (ADR-0024)
- PasswordResetToken (UserId, TokenHash, CreatedAt, ExpiresAt, UsedAt?, InvalidatedAt?) — global, single use, task 3.8
- **GuestAccessToken** (Id, StayId, TokenHash, Channel: CheckInQr/RoomQrVerified, IssuedAt, ExpiresAt, IssuedBy, RevokedAt, RevocationReason) — owned by FrontDesk since task 3.1 (ADR-0022); listed here with Identity's entities for history

User N—N Tenant (Membership); User 1—N RoleAssignment; Stay 1—N GuestAccessToken (one per guest device).

## PropertySetup
- **PropertySettings** (PropertyId, TimeZoneId, Currency, CheckInTime, CheckOutTime, DefaultLanguage, Languages[], InspectionRequired, RoomChargeAllowed, ReversalLimit)
- Floor (Number, Name)
- **RoomType** (Code, Name, BaseOccupancy, MaxOccupancy, Description, Amenities[])
- **Room** (Number, FloorId, RoomTypeId, Features[], StaticQrCodeHash, IsActive) — the static code itself is never stored (ADR-0022)
- Department (Code: FrontOffice/Housekeeping/Maintenance/FoodAndBeverage/Management)
- **Outlet** (Name, Type: Restaurant/Bar/RoomService, OpeningHours)

RoomType 1—N Room; Floor 1—N Room.

## Reservations
- **RatePlan** (Code, Name, MealPlan, CancellationPolicyId, IsDerived, ParentRatePlanId?, Derivation: PercentOff/AmountOff)
- DailyRate (RatePlanId, RoomTypeId, Date, Amount: Money) — unique (RatePlan, RoomType, Date)
- **RoomTypeInventory** (RoomTypeId, Date, PhysicalCount, OutOfOrder, Sold, Blocked, OverbookingLimit, RowVersion) — unique (RoomType, Date)
- CancellationPolicy (Name, FreeUntilHoursBeforeArrival, PenaltyType: FirstNight/Percent/Fixed, PenaltyValue)
- **Reservation** (ConfirmationNumber, Status: Confirmed/Cancelled/NoShow/InHouse/CheckedOut, Arrival, Departure, Source: Direct/Phone/WalkIn/OTA(mock), BookerGuestId, Notes, Lines[])
- ReservationLine (RoomTypeId, RatePlanId, Adults, Children, NightlyPrices[] (snapshot), CancellationPolicySnapshot, GuestIds[])
- **RoomAssignment** (ReservationLineId, RoomId, Period: daterange, Status: Active/Ended/Cancelled) — EXCLUDE constraint on (tenant, room, period)

Reservation 1—N ReservationLine; ReservationLine 1—N RoomAssignment (segments; room move ends one and starts another).

## FrontDesk
- **Stay** (ReservationLineId, CurrentRoomId, Status: InHouse/CheckedOut, ActualCheckInAt, ExpectedDeparture, ActualCheckOutAt, IsWalkIn, PrimaryGuestId, GuestIds[])
- **BusinessDay** (Date, Status: Open/Auditing/Closed, RowVersion)
- **NightAuditRun** (BusinessDate, StartedBy, StartedAt, CompletedAt, Steps[] {Name, Status, CompletedAt, Result})
- RoomOccupancy (RoomId, State: Vacant/Occupied, DueIn, DueOut) — **dimension 1**

Stay N—1 Room; Stay 1—1 ReservationLine (walk-in creates the reservation in the same command).

## Billing
- **Folio** (StayId, Status: Open/Closed, Currency, CachedBalance)
- FolioEntry (Type: Charge/Payment/Reversal, Amount: Money, Description, Category: Room/FoodAndBeverage/Service/Penalty/Other, SourceType, SourceId, BusinessDate, ReversesEntryId?, PostedBy, PostedAt) — insert-only
- Payment details on entry (Method: Cash/Card/BankTransfer/Other, Reference) — recorded, not processed
- **InvoiceRequest** (FolioId, Status: Pending/Sent/Failed, Adapter, ExternalRef)

Stay 1—1 Folio (v1); Folio 1—N FolioEntry.

## Guests
- **GuestProfile** (FirstName, LastName, Email?, Phone?, Language, VipLevel, PossibleDuplicateOf?, ErasedAt?) — task 3.7, ADR-0025; nationality and tags later
- GuestPreference (Category: Pillow/RoomLocation/Allergy/Dietary/Note, AllergyTag: Food/Room (required for allergies), Department (notes), Value, Source: Guest/Staff, RecordedBy, RecordedAt)
- Consent (Type: Marketing/ProfileStorage/AiProcessing, Granted, Source: Staff/Guest, RecordedBy?, RecordedAt) — append-only, latest wins, none = not given
- GuestReservation (ReservationId, GuestId) and StayHistoryEntry (Kind: Booked/Cancelled/CheckedIn/CheckedOut, ReservationId, StayId?, Date) — task 3.7
- StayHistoryEntry (StayId, PropertyId, Arrival, Departure, RoomTypeName, TotalSpent) — projection
- IdentityDocument (Type, Number (encrypted), Country, ExpiresAt, RetainUntil) — v1.0

## Housekeeping
- RoomCleanliness (RoomId, State: Dirty/Cleaning/Clean/Inspected, UpdatedAt, UpdatedBy) — **dimension 2**
- **CleaningTask** (RoomId, Type: Departure/Stayover/TouchUp/Request, Status: Open/Assigned/InProgress/Deferred/Completed/Cancelled/Expired (H6), AssigneeId?, PriorityScore, DueBy, SourceRequestId?, Notes)
- Inspection (CleaningTaskId, InspectorId, Result: Passed/Failed, Notes)

## Maintenance
- **WorkOrder** (RoomId? / LocationText, Category: Hvac/Plumbing/Electrical/Furniture/Other, Priority, Status: Open/Assigned/InProgress/OnHold/Completed/Cancelled, AssigneeId?, ReportedBy, SourceRequestId?, PhotoIds[])
- RoomOperationalStatus (RoomId, State: InService/OutOfOrder/OutOfService, Reason, From, To, WorkOrderId?) — **dimension 3**

## GuestServices
- **ServiceRequest** (StayId?, RoomId?, Category, Description, OriginalLanguage, TranslatedText?, Channel: GuestApp/Concierge/Staff/Automation, Status: Open/Routed/InProgress/Completed/Cancelled, RoutedToDepartment, RoutedEntityId?, Priority, SlaPolicyId, DueAt, BreachedAt?, ReopenCount)
- SlaPolicy (Category, Priority, TargetMinutes, EscalationSteps[] {AfterMinutes, NotifyRoleCodes[]})
- Escalation (RequestId, Level, NotifiedRoleCodes[], At)
- RoomPrivacy (RoomId, State: None/DoNotDisturb/MakeUpRoom, SetBy: Guest/Staff, At) — **dimension 4**
- RecoverySignal (StayId, Type: SlaBreach/RepeatRequest/Unresolved/NegativeSentiment, Weight, SourceId, At)
- **RecoveryCase** (StayId, RiskScore, Status: Open/InProgress/Resolved/Dismissed, OwnerId?, Actions[] {Type, Note, At, By})

## Dining
- **Outlet** (Code, Name (i18n), AcceptTimeoutMinutes, IsActive) — owned by Dining (ADR-0027)
- **Menu** (OutletId, Name, Sections[]) · MenuItem (Name (i18n), Description (i18n), Price: Money, Allergens[] (EU codes), IsAvailable, StockItemId?, PrepStation) — task 3.4: one menu per outlet, its sections
- **StockItem** (Name, Unit, QuantityOnHand, LowThreshold)
- **Order** (StayId?, RoomId?, OutletId, Status: Placed/Accepted/Rejected/Preparing/Ready/PickedUp/Delivered/Cancelled, Lines[] {MenuItemId, Name, UnitPrice snapshot, Qty, Notes}, Total: Money, ChargeToRoom, Channel: GuestApp/Concierge/Staff, IdempotencyKey, SourceRequestId?)
- KitchenTicket (OrderId, Station, Status: New/Preparing/Ready/Void)
- Order additionally (task 3.4): BusinessDate, ReservationId, AllergySnapshot (food allergies + dietary, no name; retention 30 days), EndReason, UnbilledLoss

## Concierge
- **Conversation** (StayId, Language, Provider, StartedAt)
- Message (Role: Guest/Assistant/Tool, Content, RedactedContent, At)
- **ToolInvocation** (ConversationId, ToolName, Arguments (jsonb), Status: Proposed/Confirmed/Executed/Rejected/Expired/Failed, IdempotencyKey, ResultRef?, ProposedAt, ExpiresAt)
- AiPolicy (Provider, EnabledTools[], SpendLimitPerStay: Money, MaxToolCallsPerHour, MaxMessagesPerDay)
- KnowledgeEntry (Topic, Content (i18n)) — hotel FAQ for `get_hotel_info`
- TranslationCacheEntry (Hash, SourceLang, TargetLang, Text)

## Automation
- **AutomationRule** (Name, TriggerEvent, Conditions (jsonb), Actions (jsonb), IsEnabled, Version, TemplateId?, CreatedBy)
- AutomationExecution (RuleId, RuleVersion, TriggerEventId, CorrelationId, Depth, Status: Succeeded/PartiallyFailed/Failed/SkippedRateLimit/SkippedDepth, ActionResults[])
- DryRunReport (RuleId, From, To, MatchCount, MatchesPerDay[], Samples[])

## Notifications
- Notification (RecipientUserId, Type, Title, Body, Link, Payload, CreatedAt, ReadAt?)
- **Handover** (task 3.9, ADR-0031: Shift, Note, PreparedBy/At, ApprovedBy/At — approved once, never by its author; HandoverItems = snapshot of the open items) — replaces the planned HandoverNote; per property, no mentions yet
- **OpenItem** (read model from events: Kind Request/Order/LateCharge/WorkOrder, SourceId, RoomNumber, Detail, Amount, OpenedAt, ClosedAt)

## Insights (read models)
- RoomBoardEntry (RoomId, RoomNumber, Floor, RoomTypeCode, Occupancy, Cleanliness, Operational, Privacy, CurrentGuestName?, ArrivalToday, ExpectedArrivalTime?, DepartureToday, Flags[], LastSequence)
- TimelineEntry (EventId, Sequence, Type, Module, Summary (i18n key + args), ActorType, ActorName, RoomNumber?, OccurredAt, CorrelationId, Payload (90-day retention))
- DailyKpi (BusinessDate, RoomsAvailable, RoomsSold, Occupancy, Adr, RevPar, RoomRevenue, FnbRevenue, RequestsCount, SlaBreachRate, AvgCleaningMinutes)

## Simulation
- Scenario (Key, Name, Definition (yaml/json), Version)
- **SimulationRun** (TenantId, ScenarioKey, Seed, Speed, Status, VirtualNow, StepIndex)

## Cross-cutting tables
`outbox_messages`, `inbox_messages` (per module schema) · `idempotency.idempotency_records` · `audit.audit_logs` (partitioned by month).

## Key relationships (summary)

```
Tenant ─< Property ─< Room >─ RoomType
                  │
Reservation ─< ReservationLine ─< RoomAssignment >─ Room
                     │
                    Stay ── Folio ─< FolioEntry
                     │ └─< GuestAccessToken
                     ├─< ServiceRequest ── (CleaningTask | WorkOrder | Order)
                     ├─< Order
                     └─< Conversation ─< ToolInvocation
GuestProfile ─< StayHistoryEntry, GuestPreference, Consent
Room ── RoomOccupancy · RoomCleanliness · RoomOperationalStatus · RoomPrivacy  → RoomBoardEntry
```
