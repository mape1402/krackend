namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Tests.Runtime.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

public sealed partial class TriggerPortRuntimeTests
{
    private sealed class LinkedRecordingDispatcher(IServiceProvider services,
        RecordingRemoteCommandDispatcher recorder) : IRemoteCommandDispatcher
    {
        public async Task DispatchAsync(RemoteCommand command, CancellationToken cancellationToken = default)
        {
            if (command.RemoteCommandTransport != RemoteCommandTransport.LinkedOrchestration)
            {
                if (!string.IsNullOrWhiteSpace(command.DispatchId))
                {
                    var owner = await services.GetRequiredService<IOrchestrationInstanceRepository>()
                        .GetById(new Id(Ulid.Parse(command.OrchestrationInstanceId)), cancellationToken);
                    if (owner.Status is not (OrchestrationInstanceStatus.Running or OrchestrationInstanceStatus.Created)) return;
                }
                // The real transport publishes a command; the activation coordinator
                // owns state transitions. A singleton recorder must not mutate its
                // root-scoped EF context across concurrent isolated activations.
                lock (recorder) recorder.RecordAttempt(command);
                return;
            }
            lock (recorder) recorder.RecordAttempt(command);
            try
            {
                await services.GetRequiredKeyedService<IRemoteCommandExecutor>(RemoteCommandTransport.LinkedOrchestration)
                    .ExecuteAsync(command, cancellationToken);
            }
            catch (Exception error) when (error is not (RemoteCommandConfigurationException or
                RemoteCommandDeliveryUncertainException or OperationCanceledException))
            {
                throw new RemoteCommandDeliveryUncertainException($"Child dispatch could not confirm delivery: {error}", error);
            }
        }
    }

    private sealed class CallbackFault
    {
        public string Parent { get; set; } = "";
        public bool Armed { get; set; }
        public bool Silent { get; set; }
        public int SuppressedCount;
    }

    private sealed class CallbackFaultEngine(SagaEngine engine, CallbackFault fault) : ISagaEngine
    {
        public Task StartOrchestrationAsync(StartIntent intent, CancellationToken cancellationToken = default)
            => engine.StartOrchestrationAsync(intent, cancellationToken);

        public Task OrchestrateAsync(ForwardIntent intent, CancellationToken cancellationToken = default)
        {
            if (fault.Armed && intent.ArtifactId == fault.Parent && intent.ExecutionResultMetadata is not null)
            {
                Interlocked.Increment(ref fault.SuppressedCount);
                if (fault.Silent) return Task.CompletedTask;
                throw new IOException("Lost child result before parent commit.");
            }
            return engine.OrchestrateAsync(intent, cancellationToken);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, true, true, true)]
    public async Task PendingChildReturnsAfterScopeRestartAndParentDispatchRecovery(bool succeeds, bool retryStart = false, bool dropCallback = false, bool sqlite = false, bool silent = false)
    {
        var parent = Build(false);
        var trigger = parent.TriggerBindings.Last().Id;
        var callTask = parent.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var worker = Work("child-worker");
        var stage = Scope("child", worker);
        var entry = new CallableEntryArtifact(Id.New(), stage.Id, Schema, Schema, [parent.OrchestrationDefinitionId]);
        var graph = new TriggerPathGraphArtifact([stage.Id, worker.Id], [new(stage.Id, worker.Id)], [])
        {
            CallableEntries = [entry], Terminals = [new(worker.Id, TriggerPathTerminalOutcome.Success)]
        };
        var child = Build(false) with
        {
            Key = "async-child", TriggerBindings = [], StageDefinitions = [stage], TriggerPathGraph = graph,
            TriggerEventPlans = [TriggerEventGraph.Expand(graph.WithCommandPaths(), entry.Id, [stage.Id], [(worker.Id, stage.Id)]).Freeze()]
        };
        parent = parent with
        {
            TriggerPathGraph = parent.TriggerPathGraph with
            {
                Calls = [new(callTask.Id, child.OrchestrationDefinitionId, child.OrchestrationVersionId,
                    child.Version, child.Checksum.Value, entry.Id)]
            },
            StageDefinitions = parent.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { OnErrorPolicy = OnErrorPolicy.StopAndCompensate }).ToArray()
            }).ToArray()
        };
        await using var database = new SqliteConnection($"Data Source={Id.New()};Mode=Memory;Cache=Shared;Default Timeout=5");
        if (sqlite) await database.OpenAsync();
        var callbackFault = new CallbackFault { Silent = silent };
        using var harness = await MessagingEngineHarness.CreateAsync(parent, services =>
        {
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator());
            if (sqlite) services.AddOrchestratorRuntimeStorageEntityFramework(options => options.UseSqlite(database.ConnectionString));
            services.AddSingleton<RecordingRemoteCommandDispatcher>();
            services.AddScoped<SagaEngine>();
            services.Replace(ServiceDescriptor.Scoped<ISagaEngine>(provider =>
                new CallbackFaultEngine(provider.GetRequiredService<SagaEngine>(), callbackFault)));
            services.Replace(ServiceDescriptor.Scoped<IRemoteCommandDispatcher, LinkedRecordingDispatcher>());
        }, sqlite ? provider => provider.GetRequiredService<RuntimeDbContext>().Database.EnsureCreatedAsync() : null);
        var childId = await MessagingEngineHarness.SeedArtifactAsync(harness.Services, child);
        await MessagingEngineHarness.SeedBackchannelAsync(harness.Services, childId, child);
        var recorder = harness.Services.GetRequiredService<RecordingRemoteCommandDispatcher>();
        if (retryStart) recorder.FailNext(new RemoteCommandDeliveryUncertainException("lost start", new IOException()));
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            MessageMetadata = new OrchestrationMessageMetadata(), Payload = new JsonObject { ["value"] = "start" }
        });
        await Eventually(() => Task.FromResult(recorder.Commands.Any(c => c.TaskKey == callTask.Key)));
        var forward = recorder.Commands.First(c => c.TaskKey == callTask.Key);
        if (retryStart)
        {
            Assert.DoesNotContain(recorder.Commands, c => c.TaskKey == worker.Key);
            await Recover();
        }
        await Eventually(() => Task.FromResult(recorder.Commands.Any(c => c.TaskKey == worker.Key)));
        var workerCommand = Assert.Single(recorder.Commands, c => c.TaskKey == worker.Key);
        Assert.Equal(OrchestrationInstanceStatus.Running, (await ReadParent()).Status);
        callbackFault.Parent = harness.ArtifactId.ToString();
        callbackFault.Armed = dropCallback;
        await using (var scope = harness.Provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISagaEngine>().OrchestrateAsync(new ForwardIntent
            {
                ArtifactId = childId.ToString(), MessageMetadata = workerCommand.MessageMetadata,
                Payload = new JsonObject { ["value"] = "child-result" },
                ExecutionResultMetadata = new OrchestrationExecutionResultMetadata { Succeeded = succeeds }
            });
        }
        if (silent)
        {
            await using var direct = harness.Provider.CreateAsyncScope();
            await Assert.ThrowsAsync<RemoteCommandDeliveryUncertainException>(() =>
                direct.ServiceProvider.GetRequiredKeyedService<IRemoteCommandExecutor>(RemoteCommandTransport.LinkedOrchestration)
                    .ExecuteAsync(forward));
        }
        await Recover();
        if (dropCallback)
        {
            Assert.True(callbackFault.SuppressedCount > 0);
            Assert.Equal(OrchestrationInstanceStatus.Running, (await ReadParent()).Status);
            var pending = await harness.Services.GetRequiredService<ITaskDispatchRepository>()
                .GetById(new Id(Ulid.Parse(forward.DispatchId)));
            Assert.Null(pending.SentOnUtc);
            callbackFault.Armed = false;
            await Recover();
        }
        async Task<OrchestrationInstance> ReadParent()
        {
            await using var scope = harness.Provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .GetById(new Id(Ulid.Parse(forward.OrchestrationInstanceId)));
        }
        Task Recover() => Eventually(async () =>
        {
            await using var scope = harness.Provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IOrchestrationDispatchRecoveryCoordinator>()
                .RecoverDispatchAsync(new Id(Ulid.Parse(forward.DispatchId)));
        });
        var expected = succeeds ? OrchestrationInstanceStatus.Completed : OrchestrationInstanceStatus.Compensated;
        await Eventually(async () => (await ReadParent()).Status == expected);
        var completed = await ReadParent();
        Assert.Equal(expected, completed.Status);
        Assert.Single(recorder.Commands, c => c.TaskKey == worker.Key);
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(20);
        }
        Assert.True(await condition(), "The durable child operation did not settle.");
    }
}
