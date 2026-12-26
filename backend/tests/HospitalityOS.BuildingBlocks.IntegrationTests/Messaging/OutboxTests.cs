using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.BuildingBlocks.IntegrationTests.Messaging;

[CollectionDefinition(Name)]
public sealed class MessagingTestGroup
{
    // Both messaging hosts process the same probe outbox, and maintenance (run here and in MaintenanceTests with clocks
    // far ahead) deletes idempotency records and outbox rows of every tenant: these classes must not overlap.
    public const string Name = "Messaging";
}

/// <summary>
/// The outbox/inbox of task 0.8 against PostgreSQL: rules E1–E4, T4 and the failure scenarios of
/// messaging-and-consistency.md §7, with the processor driven by hand and a fake clock.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OutboxTests(PostgresFixture database, MessagingHost host) : IClassFixture<MessagingHost>
{
    private const string NoteWriter = nameof(Messaging.NoteWriter);
    private const string Flaky = nameof(FlakyConsumer);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task E1_E4_event_is_written_with_its_envelope_in_the_commands_transaction()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "hello");

        var id = await PublishAsync(tenant, note, correlationId: "corr-e4");
        var row = await OutboxSql.FindAsync(database, id, Token);

        Assert.NotNull(row);
        Assert.Equal("Pending", row.Status);
        Assert.Equal("messaging_probe.note-requested", row.Type);
        Assert.Equal(1, row.SchemaVersion);
        Assert.Equal(tenant.TenantId.Value, row.TenantId);
        Assert.Equal(tenant.PropertyId.Value, row.PropertyId);
        Assert.Equal("corr-e4", row.CorrelationId);
        Assert.Null(row.CausationId);
        Assert.Equal("System", row.ActorType);
        Assert.Equal(note.NoteId, JsonDocument.Parse(row.Payload).RootElement.GetProperty("noteId").GetGuid());
    }

    [Fact]
    public async Task E1_rolled_back_command_publishes_nothing()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "rejected");

        await using var scope = Scope(tenant, "corr-e1");
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestNote(note, FailCommand: true), Token);

        Assert.True(result.IsFailure);
        Assert.Null(await OutboxSql.FindByNoteAsync(database, NoteRequested.EventType, note.NoteId, Token));
    }

    [Fact]
    public async Task Message_committed_before_a_crash_stays_pending_and_is_delivered_later()
    {
        // "Crash after commit, before publish": nothing processed the message yet; the next processor run delivers it.
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "survives");
        var id = await PublishAsync(tenant, note);
        Assert.Equal("Pending", (await OutboxSql.FindAsync(database, id, Token))!.Status);

        await DrainAsync();

        var row = await OutboxSql.FindAsync(database, id, Token);
        Assert.Equal("Processed", row!.Status);
        Assert.NotNull(row.ProcessedAt);
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
    }

    [Fact]
    public async Task Message_of_a_processor_that_died_mid_batch_is_reclaimed_after_its_lease()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "orphaned");
        var id = await PublishAsync(tenant, note);
        await OutboxSql.ExecuteAsync(
            database,
            "UPDATE messaging_probe.outbox_messages SET status = 'Processing', attempts = 1, locked_until = @until WHERE id = @id",
            id,
            Token,
            ("until", host.Clock.UtcNow.AddMinutes(1)));

        await DrainAsync();
        Assert.Equal("Processing", (await OutboxSql.FindAsync(database, id, Token))!.Status);

        host.Clock.Advance(TimeSpan.FromMinutes(2));
        await DrainAsync();

        Assert.Equal("Processed", (await OutboxSql.FindAsync(database, id, Token))!.Status);
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
    }

    [Fact]
    public async Task E3_transient_failure_retries_with_backoff_and_each_consumer_handles_once()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "flaky", FailTimes: 2);
        var id = await PublishAsync(tenant, note);

        await DrainAsync();
        var afterFirst = await OutboxSql.FindAsync(database, id, Token);
        await DrainAsync();
        var notDueYet = await OutboxSql.FindAsync(database, id, Token);
        host.Clock.Advance(TimeSpan.FromSeconds(1.3));
        await DrainAsync();
        var afterSecond = await OutboxSql.FindAsync(database, id, Token);
        host.Clock.Advance(TimeSpan.FromSeconds(2.5));
        await DrainAsync();
        var afterThird = await OutboxSql.FindAsync(database, id, Token);

        Assert.Equal(("Pending", 1), (afterFirst!.Status, afterFirst.Attempts));
        Assert.InRange(afterFirst.NextAttemptAt - host.Clock.UtcNow.AddSeconds(-3.8), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.21));
        Assert.Contains(Flaky, afterFirst.LastError, StringComparison.Ordinal);
        Assert.Equal(1, notDueYet!.Attempts);
        Assert.Equal(("Pending", 2), (afterSecond!.Status, afterSecond.Attempts));
        Assert.Equal("Processed", afterThird!.Status);
        Assert.Equal(3, host.Flaky.Attempts(note.NoteId));
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, Flaky, Token));
    }

    [Fact]
    public async Task E3_poison_message_fails_after_max_attempts_without_affecting_other_consumers_and_can_be_replayed()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "poison", AlwaysFail: true);
        var id = await PublishAsync(tenant, note);

        for (var attempt = 0; attempt < MessagingHost.MaxAttempts; attempt++)
        {
            await DrainAsync();
            host.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var failed = await OutboxSql.FindAsync(database, id, Token);
        Assert.Equal(("Failed", MessagingHost.MaxAttempts), (failed!.Status, failed.Attempts));
        Assert.Contains("Flaky consumer failed", failed.LastError, StringComparison.Ordinal);
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
        Assert.Equal(0L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, Flaky, Token));

        // The operator fixes the cause and replays through the platform endpoint.
        host.Flaky.Heal(note.NoteId);
        using var admin = await PlatformAdminAsync();
        using var replay = await admin.PostAsync($"/api/outbox-messages/{id}/replay", null, Token);
        await DrainAsync();

        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal("Processed", (await OutboxSql.FindAsync(database, id, Token))!.Status);
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, Flaky, Token));
    }

    [Fact]
    public async Task E2_duplicate_delivery_is_skipped_by_the_inbox()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "twice");
        var id = await PublishAsync(tenant, note);
        await DrainAsync();

        // At-least-once delivery: the same message comes again (e.g. a lost status update after processing).
        await OutboxSql.ExecuteAsync(
            database,
            "UPDATE messaging_probe.outbox_messages SET status = 'Pending', next_attempt_at = @now WHERE id = @id",
            id,
            Token,
            ("now", host.Clock.UtcNow));
        await DrainAsync();

        Assert.Equal("Processed", (await OutboxSql.FindAsync(database, id, Token))!.Status);
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, NoteWriter, Token));
        Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, note.NoteId, Flaky, Token));
    }

    [Fact]
    public async Task Parallel_processors_never_handle_a_message_twice()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var notes = Enumerable.Range(0, 40).Select(index => new NoteRequested(Guid.CreateVersion7(), $"parallel {index}")).ToList();
        foreach (var note in notes)
        {
            await PublishAsync(tenant, note);
        }

        // Four processors at once, each with batches of five, until nothing is due.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(DrainAsync, Token)));

        var handled = await TenantSql.ScalarAsync<long>(
            database,
            tenant.TenantId,
            "SELECT count(*) FROM messaging_probe.handled WHERE consumer = @consumer AND note_id = ANY(@notes)",
            Token,
            ("consumer", NoteWriter),
            ("notes", notes.Select(note => note.NoteId).ToArray()));
        Assert.Equal(notes.Count, handled);
    }

    [Fact]
    public async Task T4_consumer_runs_in_the_events_tenant_with_correlation_and_causation()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "chain", Chain: true);
        var parentId = await PublishAsync(tenant, note, correlationId: "corr-chain");

        await DrainAsync();
        var childId = await OutboxSql.FindByNoteAsync(database, NoteAcknowledged.EventType, note.NoteId, Token);
        await DrainAsync();

        var child = await OutboxSql.FindAsync(database, childId!.Value, Token);
        Assert.Equal(parentId, child!.CausationId);
        Assert.Equal("corr-chain", child.CorrelationId);
        Assert.Equal(tenant.TenantId.Value, child.TenantId);

        var handledAs = await TenantSql.ScalarAsync<string>(
            database,
            tenant.TenantId,
            "SELECT current_tenant || '|' || correlation_id || '|' || causation_id FROM messaging_probe.handled WHERE note_id = @note AND consumer = 'AcknowledgementWriter'",
            Token,
            ("note", note.NoteId));
        // The consumer of the child sees the child's envelope: its causation is the parent event.
        Assert.Equal($"{tenant.TenantId}|corr-chain|{parentId}", handledAs);
    }

    [Fact]
    public async Task Replay_endpoint_is_for_platform_admins_and_only_for_failed_messages()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var id = await PublishAsync(tenant, new NoteRequested(Guid.CreateVersion7(), "fine"));
        var owner = await database.CreateStaffAsync(tenant, "OW", Token, propertyScoped: false);
        using var admin = await PlatformAdminAsync();
        using var ownerClient = host.Api.CreateClientWithClaims(
            (BuildingBlocks.Infrastructure.Security.AuthClaimTypes.Subject, owner.UserId.ToString()),
            (BuildingBlocks.Infrastructure.Tenancy.TenantClaimTypes.TenantId, tenant.TenantId.ToString()));

        using var notFailed = await admin.PostAsync($"/api/outbox-messages/{id}/replay", null, Token);
        using var unknown = await admin.PostAsync($"/api/outbox-messages/{Guid.CreateVersion7()}/replay", null, Token);
        using var byOwner = await ownerClient.PostAsync($"/api/outbox-messages/{id}/replay", null, Token);
        using var listByOwner = await ownerClient.GetAsync("/api/outbox-messages", Token);
        using var list = await admin.GetAsync("/api/outbox-messages", Token);

        Assert.Equal(HttpStatusCode.Conflict, notFailed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byOwner.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, listByOwner.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        await DrainAsync();
    }

    [Fact]
    public async Task Maintenance_deletes_processed_messages_after_seven_days_and_keeps_the_rest()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var processed = await PublishAsync(tenant, new NoteRequested(Guid.CreateVersion7(), "old"));
        await DrainAsync();
        var failed = await PublishAsync(tenant, new NoteRequested(Guid.CreateVersion7(), "kept", AlwaysFail: true));
        for (var attempt = 0; attempt < MessagingHost.MaxAttempts; attempt++)
        {
            await DrainAsync();
            host.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var tasks = host.Api.Services.GetRequiredService<BuildingBlocks.Infrastructure.Maintenance.MaintenanceTasks>();
        await tasks.RunAsync(Token);
        var afterOneDay = await OutboxSql.FindAsync(database, processed, Token);
        host.Clock.Advance(TimeSpan.FromDays(8));
        var pending = await PublishAsync(tenant, new NoteRequested(Guid.CreateVersion7(), "new"));
        await tasks.RunAsync(Token);

        Assert.NotNull(afterOneDay);
        Assert.Null(await OutboxSql.FindAsync(database, processed, Token));
        Assert.Equal("Failed", (await OutboxSql.FindAsync(database, failed, Token))!.Status);
        Assert.Equal("Pending", (await OutboxSql.FindAsync(database, pending, Token))!.Status);
        await DrainAsync();
    }

    private async Task<Guid> PublishAsync(SeededTenant tenant, NoteRequested note, string? correlationId = null)
    {
        await using var scope = Scope(tenant, correlationId ?? Guid.NewGuid().ToString("N"));
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestNote(note), Token);
        return result.Value;
    }

    private AsyncServiceScope Scope(SeededTenant tenant, string correlationId)
    {
        var scope = host.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        scope.ServiceProvider.GetRequiredService<CorrelationContext>().Set(correlationId);
        return scope;
    }

    private async Task DrainAsync()
    {
        while (await host.Processor.ProcessBatchAsync(Token) > 0)
        {
        }
    }

    // The host's clock is fake (and moved ahead), so a token from its login would not be valid yet in real time.
    private async Task<HttpClient> PlatformAdminAsync()
    {
        var admin = await database.CreateUserAsync(Token, isPlatformAdmin: true);
        return host.Api.CreateClientWithClaims(
            (BuildingBlocks.Infrastructure.Security.AuthClaimTypes.Subject, admin.UserId.ToString()),
            (BuildingBlocks.Infrastructure.Security.AuthClaimTypes.PlatformAdmin, "true"));
    }
}

/// <summary>The background processor wakes on NOTIFY: delivery is fast although it polls only once a minute.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OutboxNotificationTests(PostgresFixture database, ListeningMessagingHost host) : IClassFixture<ListeningMessagingHost>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Commit_wakes_the_processor_without_waiting_for_the_poll_interval()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "notify");
        await Task.Delay(TimeSpan.FromSeconds(1), Token); // let the processor reach its LISTEN wait

        await using (var scope = host.Api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
            await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestNote(note), Token);
        }

        await WaitUntilHandledAsync(tenant.TenantId, note.NoteId, nameof(NoteWriter), "although the poll interval is one minute");
    }

    [Fact]
    public async Task A_failing_outbox_does_not_stop_the_other_outboxes()
    {
        // BrokenOutbox's loop fails on every pass (its table does not exist); it is registered before both probes.
        var tenant = await database.CreateTenantAsync(Token);
        var note = new NoteRequested(Guid.CreateVersion7(), "next to a broken outbox");
        var ping = new Pinged(Guid.CreateVersion7());
        await Task.Delay(TimeSpan.FromSeconds(1), Token);

        await SendAsync(tenant, new RequestNote(note));
        await SendAsync(tenant, new RequestPing(ping));

        await WaitUntilHandledAsync(tenant.TenantId, note.NoteId, nameof(NoteWriter), "next to a failing outbox");
        await WaitUntilHandledAsync(tenant.TenantId, ping.NoteId, nameof(PingWriter), "next to a failing outbox");
    }

    [Fact]
    public async Task A_slow_consumer_holds_back_only_its_own_outbox()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var held = new NoteRequested(Guid.CreateVersion7(), ConsumerGate.HoldText);
        var ping = new Pinged(Guid.CreateVersion7());
        await Task.Delay(TimeSpan.FromSeconds(1), Token);

        try
        {
            // The probe outbox's loop now waits in GateConsumer; the fast outbox's event must not wait behind it.
            await SendAsync(tenant, new RequestNote(held));
            await SendAsync(tenant, new RequestPing(ping));

            await WaitUntilHandledAsync(tenant.TenantId, ping.NoteId, nameof(PingWriter), "while another outbox is held");
            Assert.Equal(0, await OutboxSql.HandledAsync(database, tenant.TenantId, held.NoteId, nameof(GateConsumer), Token));
        }
        finally
        {
            host.Gate.Release();
        }

        await WaitUntilHandledAsync(tenant.TenantId, held.NoteId, nameof(GateConsumer), "after the gate opened");
    }

    private async Task SendAsync(SeededTenant tenant, ICommand<Result<Guid>> command)
    {
        await using var scope = host.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, Token);
        Assert.True(result.IsSuccess);
    }

    private async Task WaitUntilHandledAsync(TenantId tenantId, Guid noteId, string consumer, string context)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
        while (await OutboxSql.HandledAsync(database, tenantId, noteId, consumer, Token) == 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), $"{consumer} did not handle the event within 15 s {context}.");
            await Task.Delay(100, Token);
        }
    }
}

/// <summary>
/// A processor that stops (a deploy, a restart, a test host disposed) while it delivers a batch hands the unfinished
/// messages back at once; before, they stayed claimed until the one-minute lease ran out, and every other processor
/// waited for it (the "folio not opened within 60 s" flake of the FrontDesk tests).
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OutboxShutdownTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stopping_processor_hands_its_claimed_messages_back_at_once_instead_of_after_the_lease()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var held = new NoteRequested(Guid.CreateVersion7(), ConsumerGate.HoldText);
        var stopping = new ListeningMessagingHost(database);
        await stopping.InitializeAsync();
        Guid id;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), Token); // let the processor reach its LISTEN wait
            await using (var scope = stopping.Api.Services.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
                id = (await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestNote(held), Token)).Value;
            }

            // The background loop has claimed it and waits in the held consumer.
            var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
            while ((await OutboxSql.FindAsync(database, id, Token))!.Status != "Processing")
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), "The processor did not claim the message within 15 s.");
                await Task.Delay(100, Token);
            }
        }
        finally
        {
            // The host stops while the delivery is still held (the gate stays closed).
            await stopping.Api.DisposeAsync();
        }

        var released = await OutboxSql.FindAsync(database, id, Token);
        Assert.Equal("Pending", released!.Status);
        Assert.Equal(0, released.Attempts); // the interrupted delivery is not counted as a failed attempt

        // The next processor takes it on its first pass, its clock still at the run's time: no lease had to run out.
        var next = new MessagingHost(database);
        await next.InitializeAsync();
        try
        {
            while (await next.Processor.ProcessBatchAsync(Token) > 0)
            {
            }

            Assert.Equal("Processed", (await OutboxSql.FindAsync(database, id, Token))!.Status);
            Assert.Equal(1L, await OutboxSql.HandledAsync(database, tenant.TenantId, held.NoteId, nameof(NoteWriter), Token));
        }
        finally
        {
            await next.DisposeAsync();
            stopping.Gate.Release();
        }
    }
}
