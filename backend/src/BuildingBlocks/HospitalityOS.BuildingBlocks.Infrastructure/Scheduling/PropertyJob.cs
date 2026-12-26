using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;

/// <summary>
/// A command a module runs for every property on a schedule (e.g. extending the inventory horizon, task 1.3). The
/// properties come from <see cref="Schema"/>.<see cref="Table"/>, of which the platform role may read only the columns
/// <c>tenant_id</c> and <c>property_id</c> (column-level grant in the module's migration); the command itself runs as
/// the application role in that property's tenant context (rule T4), like an integration event consumer.
/// <see cref="Interval"/>: its own period (e.g. the SLA sweep every 30 s, task 3.3); <see langword="null"/> runs it with
/// the daily jobs at <see cref="PropertyJobOptions.Interval"/>. <see cref="Manual"/>: never scheduled — only run by name
/// (<see cref="PropertyJobRunner.RunJobAsync"/>), e.g. a read-model rebuild started by an administrator.
/// </summary>
public sealed record PropertyJob(string Name, string Schema, string Table, Func<IDispatcher, CancellationToken, Task<Result>> Run, TimeSpan? Interval = null, bool Manual = false);
