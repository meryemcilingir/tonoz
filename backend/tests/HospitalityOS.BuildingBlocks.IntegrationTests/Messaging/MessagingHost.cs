using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.BuildingBlocks.IntegrationTests.Messaging;

/// <summary>
/// The API with the probe messaging module, a fake clock and the background processor switched off: tests drive
/// <see cref="OutboxProcessor.ProcessBatchAsync(CancellationToken)"/> themselves (several in parallel when needed). Small batches and
/// three attempts keep failure scenarios short.
/// </summary>
public sealed class MessagingHost(PostgresFixture database) : IAsyncLifetime
{
    public const int MaxAttempts = 3;
    public const int BatchSize = 5;

    public FakeClock Clock { get; } = new(TestClock.Now);

    public FlakyState Flaky { get; } = new();

    public ApiFactory Api { get; private set; } = null!;

    public OutboxProcessor Processor => Api.Services.GetRequiredService<OutboxProcessor>();

    public async ValueTask InitializeAsync()
    {
        await MessagingProbeSchema.EnsureCreatedAsync(database, TestContext.Current.CancellationToken);
        Api = new ApiFactory(
            database,
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(Clock));
                services.AddSingleton(Flaky);
                services.AddSingleton(ConsumerGate.Open());
                services.AddRequestHandlers(typeof(MessagingHost).Assembly);
                services.AddModuleMessaging(NoteRequested.Schema, hasOutbox: true, typeof(MessagingHost).Assembly);
            },
            settings: new Dictionary<string, string>
            {
                [$"{OutboxOptions.SectionName}:Enabled"] = "false",
                [$"{OutboxOptions.SectionName}:MaxAttempts"] = MaxAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [$"{OutboxOptions.SectionName}:BatchSize"] = BatchSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [$"{OutboxOptions.SectionName}:BaseBackoff"] = "00:00:01",
            });
        await Api.StartAsync();
    }

    public ValueTask DisposeAsync() => Api.DisposeAsync();
}

/// <summary>
/// Same probe module with the background processor on and a one-minute poll: only NOTIFY can make it fast. Two more
/// outboxes: <see cref="BrokenOutbox"/> (registered before the probe; its loop always fails) and
/// <see cref="Pinged.Schema"/> (registered last: a single loop over all outboxes would reach it only after the others).
/// </summary>
public sealed class ListeningMessagingHost(PostgresFixture database) : IAsyncLifetime
{
    public ApiFactory Api { get; private set; } = null!;

    public ConsumerGate Gate { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await MessagingProbeSchema.EnsureCreatedAsync(database, TestContext.Current.CancellationToken);
        Api = new ApiFactory(
            database,
            configureServices: services =>
            {
                services.AddSingleton(new FlakyState());
                services.AddSingleton(Gate);
                services.AddRequestHandlers(typeof(ListeningMessagingHost).Assembly);
                services.AddModuleMessaging(BrokenOutbox.Schema, hasOutbox: true, consumerAssembly: null);
                services.AddModuleMessaging(NoteRequested.Schema, hasOutbox: true, typeof(ListeningMessagingHost).Assembly);
                services.AddModuleMessaging(Pinged.Schema, hasOutbox: true, consumerAssembly: null);
            },
            settings: new Dictionary<string, string>
            {
                [$"{OutboxOptions.SectionName}:Enabled"] = "true",
                [$"{OutboxOptions.SectionName}:PollInterval"] = "00:01:00",
            });
        await Api.StartAsync();
    }

    public ValueTask DisposeAsync()
    {
        Gate.Release();
        return Api.DisposeAsync();
    }
}
