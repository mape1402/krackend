using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Runtime.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

if (args.Length != 4 || !int.TryParse(args[1], out var iterations) || iterations is < 10 or > 10000
    || !Regex.IsMatch(args[2], "^[0-9a-f]{40}$") || !Regex.IsMatch(args[3], "^NovaEc110_[A-Za-z0-9_]+$"))
    throw new ArgumentException("Provide fresh evidence path,10-10000 iterations,source SHA and dedicated NovaEc110_ database name.");
if (File.Exists(args[0])) throw new InvalidOperationException("Retained evidence cannot be overwritten.");
var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("EC110_SQL_CONNECTION")
    ?? throw new InvalidOperationException("EC110_SQL_CONNECTION is required."));
if (connection.DataSource != "127.0.0.1,14339") throw new InvalidOperationException("Only the dedicated loopback SQL instance is permitted.");
connection.InitialCatalog = "master";
string serverVersion;
await using (var master = new SqlConnection(connection.ConnectionString))
{
    await master.OpenAsync();
    using var exists = master.CreateCommand(); exists.CommandText = "SELECT DB_ID(@name)";
    exists.Parameters.AddWithValue("@name", args[3]);
    if (await exists.ExecuteScalarAsync() is not DBNull) throw new InvalidOperationException("A fresh database is required; no existing database is reset.");
    using var version = master.CreateCommand(); version.CommandText = "SELECT @@VERSION";
    serverVersion = (string)(await version.ExecuteScalarAsync())!;
}
connection.InitialCatalog = args[3];
var connectionString = connection.ConnectionString;
var legacyOptions = new SortedDictionary<string, object?>();
void Configure(IServiceCollection services) => services.AddOrchestratorRuntimeStorageEntityFramework(
    db => db.UseSqlServer(connectionString), storage =>
    {
        foreach (var (name, value) in new[] { ("PersistRoutineExecutionTransitions", true),
                     ("PersistSuccessfulTransportOutcomes", true), ("EmbedCurrentTransportState", false) })
        {
            var property = storage.GetType().GetProperty(name);
            if (property is not null) property.SetValue(storage, value);
            legacyOptions[name] = property?.GetValue(storage) ?? "removed; canonical contract is unconditional";
        }
        storage.UseKrackendSqlServerRuntime();
    });
var schemaServices = new ServiceCollection(); schemaServices.AddLogging(); schemaServices.AddKrackendOrchestrationsRuntime(); Configure(schemaServices);
await using (var schemaProvider = schemaServices.BuildServiceProvider())
await using (var schemaScope = schemaProvider.CreateAsyncScope())
    await schemaScope.ServiceProvider.GetRequiredService<RuntimeDbContext>().Database.EnsureCreatedAsync();
using var harness = await RuntimeBenchmarkHarness.CreateAsync(new BenchmarkArtifactFactory().Create(), Configure);
var samples = new List<object>(); var successful = new List<double>(); var accepted = 0; var failed = 0; var pending = 0;
var cold = Stopwatch.StartNew(); await Execute(-1, false); cold.Stop();
for (var i = 0; i < 9; i++) await Execute(-2 - i, false);
var measured = Stopwatch.StartNew();
for (var i = 0; i < iterations; i++) await Execute(i, true);
measured.Stop();
await using var audit = new RuntimeDbContext(new DbContextOptionsBuilder<RuntimeDbContext>().UseSqlServer(connectionString).Options);
var persisted = new
{
    instances = await audit.OrchestrationInstances.CountAsync(),
    completedInstances = await audit.OrchestrationInstances.CountAsync(x => x.Status == OrchestrationInstanceStatus.Completed),
    tasks = await audit.TaskExecutions.CountAsync(), attempts = await audit.TaskExecutionAttempts.CountAsync(),
    completedAttempts = await audit.TaskExecutionAttempts.CountAsync(x => x.CompletedOnUtc.HasValue),
    dispatches = await audit.TaskDispatches.CountAsync(),
    acknowledgedDispatches = await audit.TaskDispatches.CountAsync(x => x.AcknowledgedOnUtc.HasValue),
    immutableCallbackReceipts = await audit.TaskDispatches.CountAsync(x => x.CallbackReceiptId != null),
    transitions = await audit.ExecutionTransitions.CountAsync()
};
string delayedDurability;
await using (var control = new SqlConnection(connectionString))
{
    await control.OpenAsync(); using var query = control.CreateCommand();
    query.CommandText = "SELECT delayed_durability_desc FROM sys.databases WHERE name=DB_NAME()";
    delayedDurability = (string)(await query.ExecuteScalarAsync())!;
}
var ordered = successful.Order().ToArray();
double? Percentile(double q) => ordered.Length == 0 ? null : ordered[(int)Math.Ceiling(ordered.Length * q) - 1];
var expected = iterations + 10;
var auditPassed = persisted.instances == expected && persisted.completedInstances == expected && persisted.tasks == expected
    && persisted.attempts == expected && persisted.completedAttempts == expected && persisted.dispatches == expected
    && persisted.acknowledgedDispatches == expected && persisted.transitions > 0 && delayedDurability == "DISABLED";
var binaries = Directory.GetFiles(AppContext.BaseDirectory, "Krackend.*.dll").ToDictionary(path => Path.GetFileName(path)!,
    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant());
await using var output = new FileStream(args[0], FileMode.CreateNew, FileAccess.Write, FileShare.None);
await JsonSerializer.SerializeAsync(output, new
{
    schemaVersion = 1, sourceSha = args[2], checkedAt = DateTimeOffset.UtcNow,
    driverAssemblySha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(System.Reflection.Assembly.GetExecutingAssembly().Location))).ToLowerInvariant(),
    scenario = "single-stage-recorded-dispatch-callback-durable-sqlserver-v1",
    measurementScope = "Actual runtime start/callback, dedicated SQL Server with normal durability, and separate-context committed reads. Recorded transport; no real broker, shared QA/UAT host, crash injection or performance acceptance is asserted.",
    provider = "Microsoft.EntityFrameworkCore.SqlServer10.0.0, optional Krackend SQL Server optimizations enabled",
    serverVersion, database = args[3], delayedDurability, legacyEquivalentHistoryOptions = legacyOptions,
    environment = "isolated local Docker SQL Server, loopback14339", concurrency = 1, warmupSagas = 10,
    runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
    processorCount = Environment.ProcessorCount, processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
    coldFirstSagaMs = cold.Elapsed.TotalMilliseconds, elapsedSeconds = measured.Elapsed.TotalSeconds,
    requested = iterations, accepted, completed = ordered.Length, failed, pending,
    usefulSagasPerSecond = ordered.Length / measured.Elapsed.TotalSeconds,
    latencyMs = new { p50 = Percentile(.5), p95 = Percentile(.95), p99 = Percentile(.99), max = ordered.Length == 0 ? (double?)null : ordered[^1] },
    persisted, durableAuditPassed = auditPassed, binaries, acceptanceThresholds = (object?)null, humanAcceptancePending = true, samples
}, new JsonSerializerOptions { WriteIndented = true });
Console.WriteLine(JsonSerializer.Serialize(new { completed = ordered.Length, failed, pending, durableAuditPassed = auditPassed, evidencePath = args[0] }));
return failed == 0 && pending == 0 && ordered.Length == iterations && auditPassed ? 0 : 1;

async Task Execute(int iteration, bool record)
{
    var clock = Stopwatch.StartNew(); var outcome = "failed"; string? errorType = null;
    var count = harness.Dispatcher.Commands.Count;
    try
    {
        await harness.StartAsync(new JsonObject { ["value"] = "synthetic" }, "benchmark-" + Guid.NewGuid().ToString("N"));
        if (record) accepted++;
        if (harness.Dispatcher.Commands.Count != count + 1) throw new InvalidOperationException("Expected exactly one dispatch.");
        var command = harness.Dispatcher.Commands[^1];
        await harness.ForwardAsync(command, new JsonObject { ["value"] = "completed" }, new OrchestrationExecutionResultMetadata { Succeeded = true });
        await using var read = new RuntimeDbContext(new DbContextOptionsBuilder<RuntimeDbContext>().UseSqlServer(connectionString).Options);
        var id = new Id(Ulid.Parse(command.OrchestrationInstanceId));
        var state = await read.OrchestrationInstances.AsNoTracking().SingleAsync(x => x.Id == id);
        outcome = state.Status == OrchestrationInstanceStatus.Completed ? "completed" : "pending";
    }
    catch (Exception exception)
    {
        if (!record) throw new InvalidOperationException("Synthetic warmup failed.", exception);
        errorType = exception.GetType().Name;
    }
    clock.Stop();
    if (!record) { if (outcome != "completed") throw new InvalidOperationException("Warmup did not complete."); return; }
    if (outcome == "completed") successful.Add(clock.Elapsed.TotalMilliseconds); else if (outcome == "pending") pending++; else failed++;
    samples.Add(new { iteration, outcome, elapsedMs = clock.Elapsed.TotalMilliseconds, errorType });
}
