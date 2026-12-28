# Modules, Boundaries and Dependencies

15 business modules + Simulation. In a monolith a module is cheap (a schema and two projects); clear small modules are easier to keep clean than few large ones.

## 1. Module catalogue

| # | Module | Schema | Owns (source of truth) | Does NOT own | First release |
|---|---|---|---|---|---|
| 1 | **Platform** | `platform` | Tenants, property registry, plans/limits, feature flags, demo sandbox lifecycle | Users, room structure | v0.1 |
| 2 | **Identity** | `identity` | Users, memberships, roles, permissions, scoped role assignments, invitations, staff token issuing | Guest profile data, guest access tokens (FrontDesk, ADR-0022) | v0.1 |
| 3 | **PropertySetup** | `property` | Property settings (timezone, currency, check-in/out times, policies), floors, room types, rooms, departments, outlets | Room status, prices | v0.1 |
| 4 | **Reservations** | `reservations` | Rate plans, daily rates, room-type inventory, reservations, room assignments, cancellation policies, availability search | Stay lifecycle, money | v0.1 |
| 5 | **FrontDesk** | `frontdesk` | Stays, check-in/out, walk-in, extension, room move, no-show, business date, night audit, **Occupancy dimension**, **guest access** (stay-bound tokens, room QR verification, guest sessions; ADR-0022, v0.2) | Folio entries | v0.1 |
| 6 | **Billing** | `billing` | Folios, append-only folio entries, recorded payments, invoice requests (adapter) | Prices, orders | v0.1 |
| 7 | **Guests** | `guests` | Guest profiles, preferences, stay history, consents, retention/erasure | ID document processing (adapter) | v0.1 (basic) / v0.2 |
| 8 | **Housekeeping** | `housekeeping` | **Cleanliness dimension**, cleaning tasks, sequencing, inspections, assignments | Guest request intake | v0.1 |
| 9 | **Maintenance** | `maintenance` | Work orders, **Operational dimension** (OOO/OOS with reason and period) | Inventory numbers (emits events) | v0.1 (basic) |
| 10 | **GuestServices** | `guestservices` | Service requests (intake, routing, guest-visible status), **Privacy dimension** (DND/MUR), SLA policies, escalations, Guest Recovery signals and cases | Task execution | v0.2 |
| 11 | **Dining** | `dining` | Menus, room-service orders, KDS tickets, simple stock | Charges (sends to Billing) | v0.2 |
| 12 | **Concierge** | `concierge` | AI conversations, tool registry, AI provider abstraction, AI policies/limits, translation service | Business actions (calls contracts) | v0.2 (translation) / v0.3 |
| 13 | **Automation** | `automation` | Rules (DSL), templates, executions, dry-runs | Business actions (calls contracts) | v0.4 |
| 14 | **Notifications** | `notifications` | Notification center, delivery (SignalR, email adapter), shift handover notes | Business state | v0.1 (basic) / v0.2 |
| 15 | **Insights** | `insights` | Read models: Live Room Board, Ops Timeline, KPIs, reports | Any write-side state | v0.1 (board, timeline) |
| + | **Simulation** | `simulation` | Scenario definitions, deterministic runner (demo tenants only) | Everything else | v0.2 |

### Why these boundaries

- **Reservations vs FrontDesk**: a reservation is a future commitment; a stay is physical presence. Different lifecycles, rules and users — the industry splits them the same way.
- **Room status split in four dimensions** (ADR-0005): each dimension is owned by the module that is the authority for it; the Live Room Board in Insights composes them. No module writes another module's dimension.
- **GuestServices vs Housekeeping/Maintenance/Dining**: tracking a request (SLA, guest-visible status, recovery) is a different responsibility from executing it. "Bring towels" lives in GuestServices and becomes a task in Housekeeping; the task's completion closes the request. SLA is computed in one place.
- **Concierge and Automation have no business logic**: they are orchestrators calling public contracts, so AI or automation can never do what a normal authorised user could not; the same validation and authorization run.
- **Insights only reads**: CQRS where it pays off (dashboards, timeline), not everywhere.
- **Billing depends on no business module**: money is the most stable, least coupled module; everyone sends events to it.

## 2. Dependency rules

1. A module calls another only through `X.Contracts`.
2. Synchronous calls form an **acyclic** graph (architecture test). A synchronous dependency is the use of another module's non-event Contracts types (interfaces, DTOs, ids); consuming its integration events is asynchronous and creates no edge — the architecture test measures exactly that (refined 2026-12-13, owner, when Billing began consuming FrontDesk's events while FrontDesk calls Billing at check-out).
3. Synchronous calls are **queries**, except:
   - **Atomic stay operations** (ADR-0016, supersedes ADR-0004): `CheckIn`, `WalkIn`, `ExtendStay`, `MoveRoom` (FrontDesk → Reservations) and `CheckOut` (FrontDesk → Billing, Reservations; ADR-0020) share one DB transaction. `DeactivateRoom` (ADR-0021, `DELETE /api/rooms/{id}`) is FrontDesk's too: it locks the room, checks its own in-house stays and Reservations' segments, and deactivates the room through PropertySetup's contract in the same transaction.
   - **Orchestrators** (Night Audit in FrontDesk, Concierge, Automation, Simulation) may call whitelisted public commands; each call is its own transaction and each step is idempotent and resumable.
   - **Insights rebuild** (owner, 2026-12-14) is an orchestrator of the same kind: a maintenance job an administrator starts by hand, outside normal run time, that may call the source modules' **query** contracts to rebuild the read models. Only this job may do so; Insights' run-time rule — fed by integration events only, no synchronous dependency — is unchanged. Not in v0.1 (roadmap, phase 5).
   - **Open-items rebuild** (owner, 2026-12-26, ADR-0031 amendment) is the same kind for the shift handover's read model in Notifications: the process mode `rebuild-open-items`, run after the migrations, calls the four `I…OpenWork` query contracts of GuestServices, Dining, Billing and Maintenance. Only `RebuildOpenItems` uses them; at run time the open items still come from events only.
4. All other cross-module side effects are integration events through the outbox (eventual consistency).

## 3. Synchronous dependency graph

```
Identity        → Platform
PropertySetup   → Platform
Reservations    → PropertySetup, Guests (writes in the booking transaction: the booker's profile, ADR-0025)
Billing         → PropertySetup
Guests          → Identity (the caller's roles decide the department view, matrix note 7)
FrontDesk       → Reservations*, Billing*, Housekeeping, Maintenance, Guests, PropertySetup, Platform (guest app hotel info: name and accent, task 3.2)
                  (Housekeeping, Maintenance: room readiness queries for F1 and M4, tasks 2.1 and 2.3)
Housekeeping    → PropertySetup, Identity (query: may this user clean here — assignee check; who can be assigned; task 2.2), Platform (feature flag, task 5.9)
Maintenance     → PropertySetup, Identity (query: may this user carry out work orders here; who can be assigned; task 2.4)
GuestServices   → FrontDesk (active stay lookup: `IFrontDeskApi`, task 3.3), PropertySetup, Reservations (query: an arriving reservation for an early check-in, ADR-0026)
Dining          → FrontDesk (in-house stay, business date), PropertySetup, Guests (query: food allergies of a reservation's guest, task 3.4, ADR-0027)
Notifications   → Identity (recipients by permission in the property, owner 2026-12-15), PropertySetup (room numbers);
                  the open-items rebuild only (a maintenance orchestrator, §2): GuestServices, Dining, Billing, Maintenance (`I…OpenWork`)
Concierge       → Dining, GuestServices, FrontDesk, Guests, Billing, PropertySetup
                  (v0.2, task 3.6: GuestServices — a request's text and the recorded translation; Guests — the AiProcessing consent;
                  v0.3, ADR-0033: Dining `IDiningGuestOrders` — menu and quote (queries), order (orchestrator command);
                  GuestServices `IGuestServicesConcierge` — request and privacy (orchestrator commands); Billing
                  `IGuestFolioSummaries` and FrontDesk, PropertySetup — queries. Reservations is not used.)
Automation      → GuestServices, Housekeeping, Maintenance, Notifications (actions — orchestrator commands, ADR-0035), Platform (feature flag, task 5.9),
                  Identity (does the rule's owner still hold the action's permission, AU9), FrontDesk (stay facts for
                  enrichment fields), Insights (the timeline history for the dry-run, AU5) — queries
Simulation      → public command contracts of all modules (demo tenants only); since 3.11 (ADR-0032) Identity
                  (`IDemoActorSessions`) and Platform (`IDemoSandboxAccess`); every scenario step goes through the HTTP endpoints
Insights        → (none at run time; event-fed). The manual rebuild job (`rebuild-insights`, §2, task 5.9a) only: PropertySetup,
                  FrontDesk (`ListInHouseStaysAsync`), Housekeeping, Maintenance (`ListPeriodsAsync`), Reservations (`ListArrivalSegmentsAsync`)

* write calls only inside the atomic stay operations of ADR-0016 (Reservations: check-in, walk-in, extension, room move, check-out — ADR-0020; Billing: check-out). FrontDesk → PropertySetup also writes once: the guarded room deactivation (ADR-0021).
```

## 4. Main asynchronous flows

| Producer → Event | Consumers → Effect |
|---|---|
| FrontDesk → `StayCheckedIn` | Billing: open folio · Guests: history · Insights: board/timeline (guest access tokens are minted at the desk on demand, ADR-0022) |
| FrontDesk → `StayCheckedOut` | Housekeeping: room → Dirty + departure task · Guests: history · Insights (guest tokens are revoked inside the check-out, ADR-0022) |
| FrontDesk → `RoomChargeDue` | Billing: post room charge (idempotent per stay + business date) |
| FrontDesk → `StayRoomMoved` | Housekeeping: old room → Dirty · Insights |
| FrontDesk → `NightAuditCompleted` | Insights: daily KPIs · Notifications |
| Reservations → `ReservationCreated/Modified/Cancelled` | Guests: history (created, cancelled; task 3.7) · Housekeeping: sequencing inputs · Insights |
| Maintenance → `RoomOperationalStatusChanged` | Reservations: adjust sellable inventory, raise conflicts · Housekeeping · Insights |
| Reservations → `InventoryConflictDetected` | Notifications: front desk alert (holders of `reservations.assign-room`) · Insights |
| Reservations → `RoomAssigned` (with ETA) | Housekeeping: arrival priority · Insights: board flags |
| Housekeeping → `RoomCleanlinessChanged` | Insights: board · Notifications: "room ready" (`readyForArrival`) to holders of `stays.check-in` |
| Housekeeping → `CleaningTaskAssigned` · Maintenance → `WorkOrderAssigned` | Notifications: the assignee |
| Maintenance → `WorkOrderCompleted` (`openPeriodId`) · `RoomOutOfServiceProlonged` | Notifications: supervisors (`rooms.set-ooo`) — return to service? / long out of service |
| GuestServices → `ServiceRequestRouted` | Housekeeping / Maintenance / Dining: create task / work order / order |
| Housekeeping/Maintenance/Dining → `*Completed` / `OrderDelivered` with `SourceRequestId` | GuestServices: close request, stop SLA clock |
| GuestServices → `SlaBreached`, `RequestEscalated`, `RecoveryCaseOpened` | Notifications · Automation · Insights |
| Dining → `OrderDelivered` | Billing: post charge · Insights |
| Every integration event | Automation: triggers · Insights: Ops Timeline |

## 5. Module documentation

When a module is started, create `docs/03-modules/<module>.md` from `_template.md`. It holds module-specific details (aggregates, feature list, endpoints, consumed/published events, open issues) and links to rule IDs and the event catalog instead of duplicating them.
