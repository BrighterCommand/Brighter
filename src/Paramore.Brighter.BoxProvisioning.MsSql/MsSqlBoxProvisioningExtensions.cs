using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.BoxProvisioning.MsSql;

/// <summary>
/// Extension methods for registering MSSQL box provisioners with <see cref="BoxProvisioningOptions"/>.
/// </summary>
public static class MsSqlBoxProvisioningExtensions
{
    /// <summary>
    /// Register MSSQL outbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddMsSqlOutbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<MsSqlOutboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var catalog = sp.GetRequiredService<MsSqlOutboxMigrationCatalog>();
                var runner = new MsSqlBoxMigrationRunner(catalog, configuration, options.MigrationLockTimeout,
                    logger: sp.GetService<ILogger<MsSqlBoxMigrationRunner>>(),
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new MsSqlOutboxProvisioner(
                    sp.GetRequiredService<MsSqlBoxDetectionHelper>(),
                    catalog,
                    sp.GetRequiredService<MsSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetService<ILogger<MsSqlOutboxProvisioner>>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register MSSQL outbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddMsSqlOutbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? outboxTableName = null,
        string? schemaName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<MsSqlOutboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                var connectionString = config.GetConnectionString(connectionName)
                    ?? throw new InvalidOperationException(
                        $"Connection string '{connectionName}' not found in configuration.");
                var dbConfig = new RelationalDatabaseConfiguration(
                    connectionString,
                    outBoxTableName: outboxTableName ?? "Outbox",
                    schemaName: schemaName,
                    binaryMessagePayload: binaryMessagePayload);
                var catalog = sp.GetRequiredService<MsSqlOutboxMigrationCatalog>();
                var runner = new MsSqlBoxMigrationRunner(catalog, dbConfig, options.MigrationLockTimeout,
                    logger: sp.GetService<ILogger<MsSqlBoxMigrationRunner>>(),
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new MsSqlOutboxProvisioner(
                    sp.GetRequiredService<MsSqlBoxDetectionHelper>(),
                    catalog,
                    sp.GetRequiredService<MsSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetService<ILogger<MsSqlOutboxProvisioner>>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register MSSQL inbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddMsSqlInbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<MsSqlInboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var catalog = sp.GetRequiredService<MsSqlInboxMigrationCatalog>();
                var runner = new MsSqlBoxMigrationRunner(catalog, configuration, options.MigrationLockTimeout,
                    logger: sp.GetService<ILogger<MsSqlBoxMigrationRunner>>(),
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new MsSqlInboxProvisioner(
                    sp.GetRequiredService<MsSqlBoxDetectionHelper>(),
                    catalog,
                    sp.GetRequiredService<MsSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetService<ILogger<MsSqlInboxProvisioner>>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register MSSQL inbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddMsSqlInbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? inboxTableName = null,
        string? schemaName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<MsSqlInboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                var connectionString = config.GetConnectionString(connectionName)
                    ?? throw new InvalidOperationException(
                        $"Connection string '{connectionName}' not found in configuration.");
                var dbConfig = new RelationalDatabaseConfiguration(
                    connectionString,
                    inboxTableName: inboxTableName ?? "Inbox",
                    schemaName: schemaName,
                    binaryMessagePayload: binaryMessagePayload);
                var catalog = sp.GetRequiredService<MsSqlInboxMigrationCatalog>();
                var runner = new MsSqlBoxMigrationRunner(catalog, dbConfig, options.MigrationLockTimeout,
                    logger: sp.GetService<ILogger<MsSqlBoxMigrationRunner>>(),
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new MsSqlInboxProvisioner(
                    sp.GetRequiredService<MsSqlBoxDetectionHelper>(),
                    catalog,
                    sp.GetRequiredService<MsSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetService<ILogger<MsSqlInboxProvisioner>>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register provisioning of the MSSQL tripped topics table that distributed circuit-breaker
    /// instances share. Pass the same table name to <c>MsSqlTrippedTopicStore</c>.
    /// </summary>
    /// <param name="options">The box provisioning options.</param>
    /// <param name="configuration">Supplies the connection string, and the schema when <paramref name="schemaName"/> is null.</param>
    /// <param name="tableName">The name of the trip table, at most 107 characters so that the index name <c>idx_{tableName}_EndedAt_TripTime</c> fits SQL Server's 128-character limit.</param>
    /// <param name="schemaName">The schema holding the trip table, or null to use the configuration's schema.</param>
    public static BoxProvisioningOptions AddMsSqlTrippedTopics(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration,
        string tableName = "BrighterTrippedTopics",
        string? schemaName = null)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
                TrippedTopicsProvisioner.Create(tableName, schemaName, configuration, effectiveSchema =>
                    new MsSqlBoxMigrationRunner(
                        new MsSqlTrippedTopicsMigrationCatalog(tableName, effectiveSchema),
                        configuration, options.MigrationLockTimeout,
                        tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope)));
        });
        return options;
    }

    // Shared by the outbox and inbox registrations; TryAdd makes calling both safe.
    private static void RegisterSharedRoleImpls(IServiceCollection services)
    {
        services.TryAddSingleton<MsSqlBoxDetectionHelper>();
        services.TryAddSingleton<MsSqlPayloadModeValidator>();
    }
}
