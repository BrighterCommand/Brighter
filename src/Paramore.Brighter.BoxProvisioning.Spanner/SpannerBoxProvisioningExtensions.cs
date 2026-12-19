#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion

using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.BoxProvisioning.Spanner;

/// <summary>
/// Extension methods for registering Spanner box provisioners with <see cref="BoxProvisioningOptions"/>.
/// </summary>
public static class SpannerBoxProvisioningExtensions
{
    /// <summary>
    /// Register Spanner outbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddSpannerOutbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var detectionHelper = sp.GetRequiredService<SpannerBoxDetectionHelper>();
                var runner = new SpannerBoxMigrationRunner(detectionHelper, configuration,
                    tracer: sp.GetService<IAmABrighterTracer>(),
                    logger: sp.GetService<ILogger<SpannerBoxMigrationRunner>>());
                return new SpannerOutboxProvisioner(
                    detectionHelper,
                    sp.GetRequiredService<SpannerPayloadModeValidator>(),
                    configuration,
                    runner);
            });
        });
        return options;
    }

    /// <summary>
    /// Register Spanner outbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddSpannerOutbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? outboxTableName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                var connectionString = config.GetConnectionString(connectionName)
                    ?? throw new InvalidOperationException(
                        $"Connection string '{connectionName}' not found in configuration.");
                var dbConfig = new RelationalDatabaseConfiguration(
                    connectionString,
                    outBoxTableName: outboxTableName ?? "Outbox",
                    binaryMessagePayload: binaryMessagePayload);
                var detectionHelper = sp.GetRequiredService<SpannerBoxDetectionHelper>();
                var runner = new SpannerBoxMigrationRunner(detectionHelper, dbConfig,
                    tracer: sp.GetService<IAmABrighterTracer>(),
                    logger: sp.GetService<ILogger<SpannerBoxMigrationRunner>>());
                return new SpannerOutboxProvisioner(
                    detectionHelper,
                    sp.GetRequiredService<SpannerPayloadModeValidator>(),
                    dbConfig,
                    runner);
            });
        });
        return options;
    }

    /// <summary>
    /// Register Spanner inbox provisioning with an explicit configuration.
    /// </summary>
    public static BoxProvisioningOptions AddSpannerInbox(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var detectionHelper = sp.GetRequiredService<SpannerBoxDetectionHelper>();
                var runner = new SpannerBoxMigrationRunner(detectionHelper, configuration,
                    tracer: sp.GetService<IAmABrighterTracer>(),
                    logger: sp.GetService<ILogger<SpannerBoxMigrationRunner>>());
                return new SpannerInboxProvisioner(
                    detectionHelper,
                    sp.GetRequiredService<SpannerPayloadModeValidator>(),
                    configuration,
                    runner);
            });
        });
        return options;
    }

    /// <summary>
    /// Register Spanner inbox provisioning with a connection name resolved from IConfiguration at runtime.
    /// </summary>
    public static BoxProvisioningOptions AddSpannerInbox(
        this BoxProvisioningOptions options,
        string connectionName,
        string? inboxTableName = null,
        bool binaryMessagePayload = false)
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                var connectionString = config.GetConnectionString(connectionName)
                    ?? throw new InvalidOperationException(
                        $"Connection string '{connectionName}' not found in configuration.");
                var dbConfig = new RelationalDatabaseConfiguration(
                    connectionString,
                    inboxTableName: inboxTableName ?? "Inbox",
                    binaryMessagePayload: binaryMessagePayload);
                var detectionHelper = sp.GetRequiredService<SpannerBoxDetectionHelper>();
                var runner = new SpannerBoxMigrationRunner(detectionHelper, dbConfig,
                    tracer: sp.GetService<IAmABrighterTracer>(),
                    logger: sp.GetService<ILogger<SpannerBoxMigrationRunner>>());
                return new SpannerInboxProvisioner(
                    detectionHelper,
                    sp.GetRequiredService<SpannerPayloadModeValidator>(),
                    dbConfig,
                    runner);
            });
        });
        return options;
    }

    /// <summary>
    /// Register Spanner trip table provisioning with an explicit configuration.
    /// </summary>
    /// <param name="options">The box provisioning options.</param>
    /// <param name="configuration">Supplies the connection string.</param>
    /// <param name="tableName">The name of the trip table.</param>
    public static BoxProvisioningOptions AddSpannerTrippedTopics(
        this BoxProvisioningOptions options,
        IAmARelationalDatabaseConfiguration configuration,
        string tableName = "BrighterTrippedTopics")
    {
        options.Add(services =>
        {
            RegisterSharedRoleImpls(services);
            services.AddSingleton<IAmABoxProvisioner>(sp =>
                TrippedTopicsProvisioner.Create(tableName, null, configuration, _ =>
                    new SpannerBoxMigrationRunner(
                        sp.GetRequiredService<SpannerBoxDetectionHelper>(), configuration,
                        tracer: sp.GetService<IAmABrighterTracer>())));
        });
        return options;
    }

    // TryAddSingleton lets both AddSpannerOutbox and AddSpannerInbox be called; the runner and
    // the provisioner share the one detection helper.
    private static void RegisterSharedRoleImpls(IServiceCollection services)
    {
        services.TryAddSingleton<SpannerBoxDetectionHelper>();
        services.TryAddSingleton<SpannerPayloadModeValidator>();
    }
}
