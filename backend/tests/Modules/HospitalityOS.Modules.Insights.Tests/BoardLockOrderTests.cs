using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Insights.Consumers;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>
/// Lock ordering of the Room Board projection (messaging-and-consistency.md, "Lock ordering"). Board consumers of one
/// property run in parallel — each outbox (FrontDesk, Housekeeping, Maintenance, Reservations) is processed on its own —
/// and all of them write <c>insights.board_rooms</c> and the property's <c>insights.board_sequences</c> row. The seed log
/// showed 40P01 when a cleanliness change (Housekeeping) had already updated room X and waited for the sequence row,
/// while a check-out (FrontDesk) held the sequence row and wanted room X for its new sequence number.
/// </summary>
public sealed class BoardLockOrderTests(PostgresFixture database)
{
    private const int Rounds = 60;
    private const string DeadlockDetected = "40P01";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Board_consumers_of_one_property_running_concurrently_never_deadlock()
    {
        var hotel = await database.StayHotelAsync(Token);
        var tenant = hotel.Hotel.Tenant;
        var rooms = hotel.Hotel.Type("DBL").RoomIds.Take(2).ToArray();
        var deadlocks = 0;
        var other = new List<Exception>();

        for (var round = 0; round < Rounds; round++)
        {
            var state = round % 2 == 0 ? "Dirty" : "Clean";
            Task[] colliding =
            [
                // Housekeeping's outbox: the cleanliness of both rooms (phase 1 writes the room row).
                .. rooms.Select(room => DeliverAsync<BoardCleanlinessConsumer, RoomCleanlinessChanged>(tenant, new RoomCleanlinessChanged(room, state))),
                // FrontDesk's outbox: check-outs of the same rooms (no own room write, the sequence update writes it).
                .. rooms.Select(room => DeliverAsync<BoardStayCheckedOutConsumer, StayCheckedOut>(
                    tenant,
                    new StayCheckedOut(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), room, hotel.Today, hotel.Today, Early: false))),
                // The night audit: every room of the property gets a new sequence number.
                DeliverAsync<BoardBusinessDateAdvancedConsumer, BusinessDateAdvanced>(tenant, new BusinessDateAdvanced(hotel.Today.AddDays(-1), hotel.Today)),
            ];

            foreach (var task in colliding)
            {
                try
                {
                    await task;
                }
                catch (Exception exception) when (SqlStateOf(exception) == DeadlockDetected)
                {
                    deadlocks++;
                }
                catch (Exception exception)
                {
                    other.Add(exception);
                }
            }
        }

        Assert.True(deadlocks == 0, $"{deadlocks} deadlock(s) (40P01) in {Rounds} rounds");
        // The board lock also covers read-then-insert (the property's business date, a room row): no 23505 either.
        Assert.Empty(other);
    }

    /// <summary>One consumer in its own scope, tenant context and transaction, as the dispatcher delivers it.</summary>
    private async Task DeliverAsync<THandler, TEvent>(SeededTenant tenant, TEvent integrationEvent)
        where THandler : IIntegrationEventHandler<TEvent>
        where TEvent : class, IIntegrationEvent
    {
        await Task.Yield();
        await using var scope = database.Api.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        var session = services.GetRequiredService<DbSession>();
        await using var transaction = await session.BeginAsync(TransactionMode.ReadWrite, Token);
        var handler = ActivatorUtilities.CreateInstance<THandler>(services);
        var context = new IntegrationEventContext(
            Guid.NewGuid(), TEvent.EventType, TEvent.SchemaVersion, tenant.TenantId, tenant.PropertyId, null, null, "System", null, TestClock.Now);
        await handler.HandleAsync(integrationEvent, context, Token);
        await transaction.CommitAsync(Token);
    }

    private static string? SqlStateOf(Exception exception) => exception switch
    {
        PostgresException postgres => postgres.SqlState,
        { InnerException: { } inner } => SqlStateOf(inner),
        _ => null,
    };
}
