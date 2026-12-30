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
using Krackend.Sagas.Orchestrations.Runtime.Engine.Persistence;
using Krackend.Sagas.Orchestrations.Tests.Runtime.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public sealed partial class TriggerPortRuntimeTests
{
    [Theory]
    [InlineData(DetachedChildPolicy.Cascade, false)]
    [InlineData(DetachedChildPolicy.LeaveRunning, false)]
    [InlineData(DetachedChildPolicy.Cascade, true)]
    [InlineData(DetachedChildPolicy.LeaveRunning, true)]
    public async Task DetachedChildSettlesTheCallOnAcceptanceAndHonorsItsUndoPolicy(DetachedChildPolicy policy, bool success)
    {
        var parent = Build(true);
        var trigger = parent.TriggerBindings.Single().Id;
        var callTask = parent.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var worker = Work("detached-worker");
        var stage = Scope("child", worker);
        var entry = new CallableEntryArtifact(Id.New(), stage.Id, Schema, Schema, [parent.OrchestrationDefinitionId]);
        var graph = new TriggerPathGraphArtifact([stage.Id, worker.Id], [new(stage.Id, worker.Id)], [])
        {
            CallableEntries = [entry], Terminals = [new(worker.Id, TriggerPathTerminalOutcome.Success)]
        };
        var child = Build(false) with
        {
            Key = "detached-child", TriggerBindings = [], StageDefinitions = [stage], TriggerPathGraph = graph,
            TriggerEventPlans = [TriggerEventGraph.Expand(graph.WithCommandPaths(), entry.Id, [stage.Id], [(worker.Id, stage.Id)]).Freeze()]
        };
        var call = new OrchestrationCallArtifact(callTask.Id, child.OrchestrationDefinitionId,
            child.OrchestrationVersionId, child.Version, child.Checksum.Value, entry.Id, false, policy);
        parent = parent with
        {
            TriggerBindings = [parent.TriggerBindings.Single() with { Compensation = Undo("trigger") }],
            TriggerPathGraph = parent.TriggerPathGraph with { Calls = [call] },
            StageDefinitions = parent.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with
                {
                    DispatchType = t.Id == callTask.Id ? TaskDispatchType.FireAndForget : t.DispatchType,
                    OnErrorPolicy = OnErrorPolicy.StopAndCompensate
                }).ToArray()
            }).ToArray()
        };
        using var harness = await MessagingEngineHarness.CreateAsync(parent, services =>
        {
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator());
            services.AddSingleton<RecordingRemoteCommandDispatcher>();
            services.Replace(ServiceDescriptor.Scoped<IRemoteCommandDispatcher, LinkedRecordingDispatcher>());
        });
        var childId = await MessagingEngineHarness.SeedArtifactAsync(harness.Services, child);
        await MessagingEngineHarness.SeedBackchannelAsync(harness.Services, childId, child);
        var recorder = harness.Services.GetRequiredService<RecordingRemoteCommandDispatcher>();
        await harness.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = harness.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}",
            MessageMetadata = new OrchestrationMessageMetadata(), Payload = new JsonObject { ["value"] = "accepted" }
        });
        await Eventually(() => Task.FromResult(recorder.Commands.Any(c => c.TaskKey == worker.Key)));
        var command = Assert.Single(recorder.Commands, c => c.TaskKey == callTask.Key && c.MessageMetadata.CompensationExecutionId is null);
        var other = Assert.Single(recorder.Commands, c => c.TaskKey == "left");
        await using (var scope = harness.Provider.CreateAsyncScope())
        {
            var task = await scope.ServiceProvider.GetRequiredService<ITaskExecutionRepository>()
                .GetById(new Id(Ulid.Parse(command.TaskExecutionId)));
            var attempt = await scope.ServiceProvider.GetRequiredService<ITaskExecutionAttemptRepository>()
                .GetById(new Id(Ulid.Parse(command.TaskExecutionAttemptId)));
            Assert.True(task.Status == TaskExecutionStatus.Completed, $"{task.Status}: {attempt.ErrorMessage}");
            var instance = await scope.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .GetById(new Id(Ulid.Parse(command.OrchestrationInstanceId)));
            Assert.Equal("accepted", TriggerPortState.Payload(instance, callTask.Id, false)["value"]!.GetValue<string>());
        }
        await harness.ForwardAsync(other, new JsonObject { ["value"] = "left" }, new() { Succeeded = success });
        await using (var scope = harness.Provider.CreateAsyncScope())
        {
            var instances = scope.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>();
            var owner = await instances.GetById(new Id(Ulid.Parse(command.OrchestrationInstanceId)));
            var linked = await instances.TryGetByStartIdempotencyKey(call.StartKey(owner.Id));
            Assert.Equal(success ? OrchestrationInstanceStatus.Completed : OrchestrationInstanceStatus.Compensated, owner.Status);
            Assert.Equal(!success && policy == DetachedChildPolicy.Cascade ? OrchestrationInstanceStatus.Compensated :
                OrchestrationInstanceStatus.Running, linked.Status);
            Assert.Equal(!success && policy == DetachedChildPolicy.Cascade ? 1 : 0, recorder.Commands.Count(c =>
                c.RemoteCommandTransport == RemoteCommandTransport.LinkedOrchestration &&
                LinkedOrchestrationCommand.Read(c).Compensate));
        }
        if (success)
        {
            var workerCommand = recorder.Commands.Single(c => c.TaskKey == worker.Key);
            await using var callback = harness.Provider.CreateAsyncScope();
            await callback.ServiceProvider.GetRequiredService<ISagaEngine>().OrchestrateAsync(new ForwardIntent
            {
                ArtifactId = childId.ToString(), MessageMetadata = workerCommand.MessageMetadata,
                ExecutionResultMetadata = new OrchestrationExecutionResultMetadata { Succeeded = false }
            });
            var owner = await callback.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .GetById(new Id(Ulid.Parse(command.OrchestrationInstanceId)));
            Assert.Equal(OrchestrationInstanceStatus.Completed, owner.Status);
        }
    }
}
