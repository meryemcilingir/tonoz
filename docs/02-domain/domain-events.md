# Integration Event Catalog

Integration events are public contracts (`<Module>.Contracts/IntegrationEvents`). Domain events internal to a module are not listed here. Update this file in the same change that adds or changes an event.

## 1. Envelope

```json
{
  "eventId": "0193b6e2-…",          // uuid v7
  "type": "frontdesk.stay-checked-in",
  "schemaVersion": 1,
  "tenantId": "…",
  "propertyId": "…",
  "occurredAt": "2026-12-12T09:30:00Z",
  "businessDate": "2026-12-12",      // when meaningful
  "correlationId": "…",
  "causationId": "…",
  "actor": { "type": "Staff|Guest|System|Automation|Concierge|Simulation", "id": "…" },
  "data": { }
}
```

Naming: `<module>.<kebab-case-past-tense>`. Versioning: additive changes only within a version; breaking change → new type name (E4, ADR-0003).

Column legend: **Rel** = first release · **Auto** = available as Automation trigger · **TL** = shown on Ops Timeline.

## 2. Events

### Platform
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `platform.tenant-created` | tenantId, name, isDemo | Identity (owner setup) | v0.1 | — | — |
| `platform.property-created` | propertyId, name | PropertySetup (defaults), Reservations (inventory horizon) | v0.1 | — | — |
| `platform.demo-sandbox-created` | tenantId, siblingTenantId, expiresAt | Insights | v0.1 | — | — |
| `platform.feature-flag-changed` | key, scope, value | All (cache invalidation) — not published in v0.4: values are read live (task 5.9) | later | — | — |

### Identity
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `identity.staff-invited` | email, roleCode, scope | Notifications (email) | v0.2 | — | ● |
| `identity.staff-joined` | userId, roleCode | Notifications | v0.2 | — | ● |
| `identity.user-access-changed` | userId | Realtime (force reconnect), permission cache | v0.1 | — | — |
| `identity.guest-access-issued` | stayId, channel | Insights | v0.2 | — | — |

### PropertySetup
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `property.room-type-changed` | roomTypeId, code, name, maxOccupancy, isDeleted | Reservations (inventory rows), Insights | v0.1 | — | — |
| `property.room-changed` | roomId, number, roomTypeId, previousRoomTypeId?, floor, isActive | Reservations (physical count), Housekeeping (a new room starts Clean; a deactivated room's unfinished tasks are cancelled, M7), Insights | v0.1 | — | — |
| `property.settings-changed` | changedKeys, timeZoneId (additive, task 2.6) | All (cache) | v0.1 | — | — |

### Reservations
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `reservations.reservation-created` | reservationId, confirmationNo, arrival, departure, roomTypes, guestId (the booker's profile, linked in the booking transaction since task 3.7, ADR-0025; null for older reservations), source, vip — no names or contact data | Guests, Housekeeping (sequencing), Insights | v0.1 | ● | ● |
| `reservations.reservation-modified` | reservationId, changes (`dates`, `roomTypes`, `ratePlans`, `occupancy`) | Guests, Housekeeping, Insights | v0.1 | ● | ● |
| `reservations.reservation-cancelled` | reservationId, penaltyAmount, currency (recorded as due, R4) | Guests, Insights | v0.1 | ● | ● |
| `reservations.reservation-no-show` | reservationId, businessDate, penaltyAmount, currency (recorded as due, F10) | Billing (penalty if folio), Insights | v0.1 | ● | ● |
| `reservations.room-assigned` | reservationId, lineId, roomId, from, to, isTypeChange (also when a modification reschedules a kept segment); `expectedArrivalTime` (additive, local `HH:mm:ss`, null when unknown) | Insights (board flags), Housekeeping | v0.1 | — | ● |
| `reservations.room-unassigned` | reservationId, lineId, roomId, from, to — a segment cancelled by unassignment, reassignment, modification, cancellation or no-show (task 2.5, owner) | Insights (arrival flags), Housekeeping (arrival priority, 2.2) | v0.1 | — | — |
| `reservations.inventory-conflict-detected` | roomTypeId, dates, reason (`PhysicalCountReduced`; `RoomOutOfOrder` critical / `RoomOutOfService` warning, M2), affectedReservationIds, roomId? (M2) | Notifications (FDM), Insights | v0.1 | ● | ● |
| `reservations.rates-changed` | ratePlanId, roomTypeId, dateRange | Insights | v0.4 | — | — |

### FrontDesk
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `frontdesk.stay-checked-in` | stayId, reservationId, reservationLineId, roomId, guestIds (empty until Guests), vip, businessDate, expectedDeparture, isWalkIn | Billing (open folio), Guests, Housekeeping (in-house copy for stayovers), Insights | v0.1 | ● | ● |
| `frontdesk.stay-checked-out` | stayId, reservationId, reservationLineId, roomId, businessDate, expectedDeparture, early | Housekeeping (Dirty + task), Guests, GuestServices, Insights; Reservations only as a fallback (ADR-0020: the check-out departs the line itself) | v0.1 | ● | ● |
| `frontdesk.stay-extended` | stayId, roomId, previousDeparture, newDeparture | Housekeeping (stayovers until the new departure), Insights | v0.1 | ● | ● |
| `frontdesk.stay-room-moved` | stayId, fromRoomId, toRoomId, businessDate, reason | Housekeeping (old room Dirty + departure clean), Insights | v0.1 | ● | ● |
| `frontdesk.room-occupancy-changed` | roomId, state (`Occupied`/`Vacant`), stayId | Insights (board) | v0.1 | — | — |
| `frontdesk.room-charge-due` | stayId, businessDate, amount, currency, ratePlan (snapshot price, R3) | Billing (post charge) | v0.1 | — | — |
| `frontdesk.night-audit-completed` | runId, businessDate, roomsOccupied, noShows, roomChargesPosted, roomRevenue, currency | Insights (DailyKpi), Notifications | v0.1 | ● | ● |
| `frontdesk.business-date-advanced` | previousBusinessDate, newBusinessDate | Reservations, Billing and Maintenance (local copy for their own reads), Housekeeping (daily stayover tasks), Insights | v0.1 | — | ● |
| `frontdesk.business-day-started` | businessDate (the property's local date when FrontDesk first opened a business day) | Reservations, Billing, Housekeeping and Maintenance (first value of the local copy, so the business date holds after midnight before the first night audit; owner, 2026-12-29) | v0.4.1 | — | — |

### Billing
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `billing.folio-opened` | folioId, stayId | Insights | v0.1 | — | — |
| `billing.charge-posted` | folioId, stayId, entryId, amount, currency, category, sourceType, sourceId | Insights (revenue), GuestHub | v0.1 | ● | ● |
| `billing.payment-recorded` | folioId, stayId, entryId, amount, currency, method | Insights | v0.1 | — | ● |
| `billing.entry-reversed` | folioId, stayId, entryId, reversalId, amount, currency, reason, aboveLimit | Insights, Notifications (if above limit) | v0.1 | ● | ● |
| `billing.folio-closed` | folioId, stayId, totalCharges, currency | Insights | v0.1 | — | — |
| `billing.late-charge-recorded` | lateChargeId, stayId, folioId, kind (`Charge`/`Credit`), amount, currency, category, sourceType, sourceId, roomNumber? | Notifications (reception: `payments.record`), Insights | v0.2 | ● | ● |
| `billing.late-charge-resolved` | lateChargeId, stayId, kind, outcome (`Settled`/`WrittenOff`/`Cancelled`), amount, currency, category, aboveLimit | Insights | v0.2 | — | ● |

### Guests
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `guests.preference-updated` | guestId, category | Housekeeping (sequencing notes), Dining (allergies) | v0.2 | ● | — |
| `guests.guest-data-erased` | guestId, reservationIds | Reservations (anonymise the booker snapshots); all modules holding guest copies | v0.2 (task 3.7) | — | — |

### Housekeeping
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `housekeeping.cleaning-task-created` | taskId, roomId, type, priority, sourceRequestId? | Insights, Notifications (assignee) | v0.1 | ● | ● |
| `housekeeping.cleaning-task-assigned` | taskId, roomId, assigneeId | Notifications, Insights | v0.1 | — | ● |
| `housekeeping.cleaning-task-completed` | taskId, roomId, durationMinutes, sourceRequestId? | GuestServices (close request), Insights | v0.1 | ● | ● |
| `housekeeping.cleaning-task-deferred` | taskId, roomId, reason (`DND`) — a not-started stayover deferred, or a started task left for later (task 3.3) | Insights | v0.2 | ● | ● |
| `housekeeping.room-cleanliness-changed` | roomId, state, `readyForArrival` (additive, 2.7: just became ready and a guest is expected today) | Insights (board), Notifications (room ready), FrontDesk (UI hint) | v0.1 | ● | ● |

### Maintenance
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `maintenance.work-order-created` | workOrderId, roomId?, category, priority, sourceRequestId? | Notifications (MTS), Insights | v0.1 | ● | ● |
| `maintenance.work-order-completed` | workOrderId, roomId?, sourceRequestId?, `openPeriodId` (additive, 2.7: the linked period still blocks the room) | GuestServices, Insights, Notifications (return to service?) | v0.1 | ● | ● |
| `maintenance.work-order-assigned` | workOrderId, roomId?, assigneeId (task 2.4) | Notifications (assignee) | v0.1 | ● | — |
| `maintenance.room-out-of-service-prolonged` | periodId, roomId, from, days (task 2.7: open-ended OOS ≥ the property's `oosWarningDays`, once per period) | Notifications (MTS, GM) | v0.1 | ● | — |
| `maintenance.room-operational-status-changed` | periodId, roomId, state (`OutOfOrder`/`OutOfService` at start, `InService` at an early return), from, to (null = open-ended OOS), reason, workOrderId? | Reservations (inventory, conflicts), Housekeeping, Insights | v0.1 | ● | ● |

### GuestServices
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `guestservices.service-request-created` | requestId, stayId, roomId, category, channel, language | Concierge (translation job for guest-app requests, task 3.6; the text is not on the event), Insights | v0.2 | ● | ● |
| `guestservices.service-request-routed` | requestId, department, category, priority, roomId?, stayId?, reservationId?, reservationLineIds, requestedFor? (early check-in), description? (task 3.3) | Housekeeping (request task / early check-in bonus) / Maintenance (work order) / Dining | v0.2 | — | ● |
| `guestservices.service-request-completed` | requestId, durationMinutes, withinSla | Insights, GuestHub | v0.2 | ● | ● |
| `guestservices.service-request-reopened` | requestId, reopenCount | Insights | v0.2 | ● | ● |
| `guestservices.service-request-cancelled` | requestId, department, category (task 3.3) | Housekeeping (drop a request task not started, an early check-in bonus) | v0.2 | ● | ● |
| `guestservices.sla-breached` | requestId, category, minutesLate | Notifications, Automation, Insights | v0.2 | ● | ● |
| `guestservices.request-escalated` | requestId, level, department, category, roomId?, notifyPermission (task 3.3: whom Notifications tells, instead of roles) | Notifications | v0.2 | ● | ● |
| `guestservices.room-privacy-changed` | roomId, state (`None`/`DoNotDisturb`/`MakeUpRoom`), stayId? | Housekeeping (defer/resume, MUR priority or task), Insights (board) | v0.2 | ● | ● |
| `guestservices.welfare-check-due` | roomId, doNotDisturbSince (H4, once per DND period, task 3.3) | Notifications (`hk.tasks.assign`) | v0.2 | ● | ● |
| `guestservices.recovery-case-opened` | caseId, stayId, roomId?, roomNumber?, riskScore, signals (kinds) | Notifications (`recovery.cases.manage`), Insights | v0.3 (4.7) | ● | ● |
| `guestservices.recovery-case-resolved` | caseId, stayId, roomNumber?, actions (count; the resolution text stays in GuestServices) | Insights | v0.3 (4.7) | — | ● |
| `guestservices.recovery-compensation-granted` | actionId, caseId, stayId, amount, currency, description | Billing (allowance on the open folio, else a late credit; once per action) | v0.3 (4.7) | — | — |
| `guestservices.recovery-credit-owner-alert` | actionId, caseId, roomNumber?, amount, currency (a GM's own credit above the limit and the owner alert amount, owner 2026-12-28) | Notifications (`org.properties.manage`: the owner) | v0.3 | ● | — |
| `guestservices.recovery-compensation-requested` | actionId, caseId, roomNumber?, amount, currency | Notifications (`recovery.compensation.approve`) | v0.3 (4.7) | ● | — |

| `guestservices.request-translated` | requestId, status (`Translated`/`NotAllowed`/`Unavailable`), text, language, simulated — the guest's words, never logged | Maintenance (work order copy, task 4.10) | v0.3 (4.10) | — | — |

### Dining
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `dining.order-placed` | orderId, stayId?, roomId?, total, currency, channel, businessDate (task 3.4) | Insights | v0.2 | ● | ● |
| `dining.order-status-changed` | orderId, stayId?, status, reason? (`Kitchen`/`NotAccepted`) | Insights | v0.2 | — | ● |
| `dining.order-delivered` | orderId, stayId, total, currency, chargeToRoom, businessDate (of placement), roomNumber?, sourceRequestId? | Billing (post charge, task 3.4; after check-out a late charge, B7), GuestServices, Insights | v0.2 | ● | ● |
| `dining.order-cancelled` | orderId, stayId?, reason (`Guest`/`Staff`/`GuestDeparted`/`AfterDelivery`), unbilledLoss, lossAmount, currency, roomNumber?, afterCharge, note? (additive, task 3.5: the reason of a cancellation after delivery) | Billing (`afterCharge`: reversal, late charge cancelled or late credit, D3/B7), Notifications (unbilled loss of a departed guest → `menu.manage`), Insights | v0.2 | ● | ● |
| `dining.stock-low` | stockItemId, name, quantity, threshold (once per crossing) | Notifications (`stock.manage`) | v0.2 | ● | ● |

### Concierge
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `concierge.tool-executed` | invocationId, stayId, roomNumber, tool, outcome (`Executed`/`Failed`) | Insights | v0.3 (4.6) | ● | ● |
| `concierge.tool-rejected` | stayId, roomNumber, tool, code | Insights | v0.3 (4.6) | — | ● |
| `concierge.limit-reached` | stayId, roomNumber, limit (`MessageLimit`/`ToolLimit`/`TokenLimit`) | Insights (the FDM notification left out ◆) | v0.3 (4.6) | ● | ● |
| `concierge.emergency-reported` | stayId, roomId, roomNumber, kind (`Fire`/`Medical`/`Safety`), language — never the guest's words (A11) | Notifications (`stays.check-in`, critical) | v0.3 (4.1) | — | — |
| `concierge.order-approval-requested` | invocationId, stayId, roomNumber, total, currency (A5) | Notifications (`folio.post-charge`) | v0.3 (4.3) | — | — |
| `concierge.translation-completed` | targetType, targetId, language | GuestServices (fill translation) | v0.2 | — | — |

### Automation
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `automation.rule-executed` | executionId, ruleId, version, triggerEventType, status (`Succeeded`/`PartiallyFailed`/`Failed`/`SkippedRateLimit`/`ConditionFailed`/`SkippedLoop`/`SkippedDepth`), depth, actionsSucceeded, actionsFailed (task 5.2) | Insights | v0.4 | — (never, AU2) | ● |
| `automation.loop-prevented` | executionId, ruleId, depth, reason (`Cycle`/`Depth`) (task 5.2) | Notifications (`automations.manage`, warning), Insights | v0.4 | — | ● |

### Notifications
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `notifications.handover-posted` | noteId, department, openItems | Insights | later (not published in 3.9: no consumer yet, ADR-0031) | ● | ● |

### Simulation
| Event | Key data | Consumers | Rel | Auto | TL |
|---|---|---|---|---|---|
| `simulation.run-started` / `run-completed` | runId, scenario, seed | Insights | v0.2 | — | ● |
