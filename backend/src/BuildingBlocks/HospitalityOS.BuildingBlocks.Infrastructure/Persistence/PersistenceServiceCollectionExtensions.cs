using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Auditing;
using HospitalityOS.BuildingBlocks.Infrastructure.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the application-role data source, the scoped unit of work (<see cref="DbSession"/>), the tenant
    /// context, the EF Core interceptors (tenant transaction, transaction guard, audit), the transaction and idempotency
    /// behaviours, and the infrastructure DbContexts (schemas <c>audit</c>, <c>idempotency</c>). Call after <c>AddDispatcher()</c>: the
    /// transaction behaviours must be the innermost steps of the pipeline.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Connection string <see cref="ConnectionStringNames.Database"/> is missing (fail closed), or the dispatcher is not registered yet.
    /// </exception>
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IDispatcher)))
        {
            throw new InvalidOperationException("Call AddDispatcher() before AddPersistence(): pipeline order is registration order.");
        }

        var connectionString = configuration.GetConnectionString(ConnectionStringNames.Database);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Fail closed: the API never starts without a database configuration.
            throw new InvalidOperationException($"Connection string '{ConnectionStringNames.Database}' is not configured.");
        }

        services.TryAddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddTenantContext();
        services.TryAddScoped<DbSession>();
        services.TryAddScoped<TenantTransactionInterceptor>();
        services.TryAddScoped<AuditSaveChangesInterceptor>();
        services.TryAddScoped<HospitalityOS.BuildingBlocks.Auditing.ISecurityEventLog, SecurityEventLog>();
        services.TryAddScoped<IdempotencyKey>();
        services.TryAddScoped<IdempotencyStore>();
        services.TryAddScoped<CorrelationContext>();
        services.TryAddScoped<AutomationActor>();
        services.TryAddScoped<ICorrelationContext>(provider => provider.GetRequiredService<CorrelationContext>());
        services.AddHttpContextAccessor();
        services.TryAddScoped<ScopePrincipal>();
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();

        // logging → validation → transaction → idempotency → handler. Idempotency runs inside the transaction so the
        // stored result commits together with the command's state change (task 0.9).
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(CommandTransactionBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(QueryTransactionBehavior<,>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(IdempotencyBehavior<,>)));

        // Infrastructure schemas, migrated before every module (registration order): audit log and idempotency records.
        services.AddModuleDbContext<AuditDbContext>(AuditDbContext.Schema);
        services.AddModuleDbContext<IdempotencyDbContext>(IdempotencyDbContext.Schema);

        return services;
    }

    /// <summary>
    /// Registers a module DbContext on the scope's shared connection with the tenant interceptors, enlists every instance
    /// in the scope's unit of work, and records it for <see cref="DatabaseMigrator"/> (migrated in registration order).
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : ModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddDbContext<TContext>((provider, options) =>
        {
            ModuleDbContextOptions.Configure(options, provider.GetRequiredService<DbSession>().Connection, schema);
            options.AddInterceptors(
                provider.GetRequiredService<TenantTransactionInterceptor>(),
                TransactionRequiredInterceptor.Instance,
                provider.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        // Replace the plain registration: every instance is tracked by the scope's DbSession, so it joins the unit of
        // work whether it was created before or after the transaction began.
        services.Replace(ServiceDescriptor.Scoped(provider =>
        {
            var context = ActivatorUtilities.CreateInstance<TContext>(provider);
            provider.GetRequiredService<DbSession>().Track(context);
            return context;
        }));

        services.AddSingleton(new ModuleDbContextRegistration(typeof(TContext), schema, MigrateAsync<TContext>));

        return services;
    }

    private static async Task<int> MigrateAsync<TContext>(IServiceProvider services, string connectionString, string schema, CancellationToken cancellationToken)
        where TContext : ModuleDbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        ModuleDbContextOptions.Configure(options, connectionString, schema);

        // Own scope: an empty tenant context; migrations run as the owner role without interceptors.
        await using var scope = services.CreateAsyncScope();
        await using var context = ActivatorUtilities.CreateInstance<TContext>(scope.ServiceProvider, options.Options);
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count();
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        return pending;
    }
}

/// <summary>A module DbContext known to the migration step.</summary>
internal sealed record ModuleDbContextRegistration(
    Type ContextType,
    string Schema,
    Func<IServiceProvider, string, string, CancellationToken, Task<int>> Migrate);
