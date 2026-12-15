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
                    logger: sp.GetService<ILogger<PostgreSqlBoxMigrationRunner>>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlOutboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetService<ILogger<PostgreSqlOutboxProvisioner>>());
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
                    logger: sp.GetService<ILogger<PostgreSqlBoxMigrationRunner>>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlOutboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetService<ILogger<PostgreSqlOutboxProvisioner>>());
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
                    logger: sp.GetService<ILogger<PostgreSqlBoxMigrationRunner>>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlInboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    configuration,
                    runner,
                    sp.GetService<ILogger<PostgreSqlInboxProvisioner>>());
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
                    logger: sp.GetService<ILogger<PostgreSqlBoxMigrationRunner>>(), lockTimeout: options.MigrationLockTimeout,
                    tracer: sp.GetService<IAmABrighterTracer>(), scope: options.MigrationHistoryScope);
                return new PostgreSqlInboxProvisioner(
                    detectionHelper,
                    catalog,
                    sp.GetRequiredService<PostgreSqlPayloadModeValidator>(),
                    dbConfig,
                    runner,
                    sp.GetService<ILogger<PostgreSqlInboxProvisioner>>());
            });
        });
        return options;
    }

    // Shared by the outbox and inbox registrations; TryAdd makes calling both safe.
    private static void RegisterSharedRoleImpls(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new PostgreSqlBoxDetectionHelper(
            sp.GetService<ILogger>() ?? sp.GetService<ILogger<PostgreSqlBoxDetectionHelper>>()));
        services.TryAddSingleton<PostgreSqlPayloadModeValidator>();
    }
}
