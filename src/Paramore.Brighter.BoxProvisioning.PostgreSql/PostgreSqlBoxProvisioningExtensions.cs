using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.BoxProvisioning.PostgreSql;

/// <summary>
/// Extension methods for registering PostgreSQL box provisioners with <see cref="BoxProvisioningOptions"/>.
/// </summary>
public static class PostgreSqlBoxProvisioningExtensions
{
    /// <summary>
    /// Register PostgreSQL outbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddPostgreSqlOutbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<PostgreSqlOutboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var catalog = sp.GetRequiredService<PostgreSqlOutboxMigrationCatalog>();
                var detectionHelper = sp.GetRequiredService<PostgreSqlBoxDetectionHelper>();
                var runner = new PostgreSqlBoxMigrationRunner(detectionHelper, catalog, configuration,
                    sp.GetRequiredService<ILoggerFactory>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlOutboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetRequiredService<ILoggerFactory>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register PostgreSQL outbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddPostgreSqlOutbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? outboxTableName = null,
        string? schemaName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<PostgreSqlOutboxMigrationCatalog>();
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
                var catalog = sp.GetRequiredService<PostgreSqlOutboxMigrationCatalog>();
                var detectionHelper = sp.GetRequiredService<PostgreSqlBoxDetectionHelper>();
                var runner = new PostgreSqlBoxMigrationRunner(detectionHelper, catalog, dbConfig,
                    sp.GetRequiredService<ILoggerFactory>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlOutboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetRequiredService<ILoggerFactory>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register PostgreSQL inbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddPostgreSqlInbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<PostgreSqlInboxMigrationCatalog>();
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var catalog = sp.GetRequiredService<PostgreSqlInboxMigrationCatalog>();
                var detectionHelper = sp.GetRequiredService<PostgreSqlBoxDetectionHelper>();
                var runner = new PostgreSqlBoxMigrationRunner(detectionHelper, catalog, configuration,
                    sp.GetRequiredService<ILoggerFactory>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlInboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetRequiredService<ILoggerFactory>());
            });
        });
        return options;
    }

    /// <summary>
    /// Register PostgreSQL inbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddPostgreSqlInbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? inboxTableName = null,
        string? schemaName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.TryAddSingleton<PostgreSqlInboxMigrationCatalog>();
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
                var catalog = sp.GetRequiredService<PostgreSqlInboxMigrationCatalog>();
                var detectionHelper = sp.GetRequiredService<PostgreSqlBoxDetectionHelper>();
                var runner = new PostgreSqlBoxMigrationRunner(detectionHelper, catalog, dbConfig,
                    sp.GetRequiredService<ILoggerFactory>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlInboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetRequiredService<ILoggerFactory>());
            });
        });
        return options;
    }

    // Shared by the outbox and inbox registrations; TryAdd makes calling both safe.
    private static void RegisterSharedRoleImpls(IServiceCollection services)
    {
        services.TryAddSingleton<PostgreSqlBoxDetectionHelper>();
        services.TryAddSingleton<PostgreSqlPayloadModeValidator>();
    }
}
