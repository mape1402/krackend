namespace Krackend.Sagas.Orchestrations.Tests.Messaging;

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pigeon.Messaging.Consuming.Dispatching;
using Pigeon.Messaging.Contracts;
using Pigeon.Messaging.InMemory;
using Pigeon.Messaging.Producing;

/// <summary>Exercises rejection callbacks through real enabled and passive Pigeon consumer routes.</summary>
public sealed class PigeonRejectedConsumerIsolationTests
{
    private const string EnabledTopic = "krackend.test.reject.enabled";
    private const string PassiveTopic = "krackend.test.reject.passive";
    private const string ReplyTopic = "krackend.test.reject.reply";

    /// <summary>Only the opted-in route publishes a failure for typed and transport rejections, including concurrent consumers.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RejectedPassiveConsumersNeverPublishCallbacks(bool typed, bool concurrent)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var rejector = new Rejector(typed, concurrent);
        var completed = new CompletionProbe();
        services.AddSingleton<IConsumeDecisionInterceptor>(rejector);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Pigeon:Domain"] = "Krackend.Rejected.Consumer.Tests" }).Build();
        var pigeon = services.AddPigeon(configuration, settings => settings.UseInMemoryBroker());
        var executions = 0;
        pigeon.AddConsumeHandler<JsonObject>(EnabledTopic, SemanticVersion.Default, "enabled", (_, _) =>
        { Interlocked.Increment(ref executions); return Task.CompletedTask; });
        pigeon.AddConsumeHandler<JsonObject>(PassiveTopic, SemanticVersion.Default, "passive", (_, _) =>
        { Interlocked.Increment(ref executions); return Task.CompletedTask; });
        pigeon.ForConsumer(EnabledTopic, SemanticVersion.Default, "enabled").UseOrchestration().AddConsumeDecisionObserver<CompletionProbe>();
        pigeon.ForConsumer(PassiveTopic, SemanticVersion.Default, "passive").AddConsumeDecisionObserver<CompletionProbe>();
        services.AddSingleton(completed);
        var replies = new ConcurrentQueue<(string Task, bool Succeeded, string Error)>();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pigeon.AddConsumeHandler<JsonObject>(ReplyTopic, SemanticVersion.Default, "runtime", (context, _) =>
        {
            var message = context.GetMetadata<OrchestrationMessageMetadata>(OrchestrationMetadataConstants.OrchestrationMessageMetadataKey);
            var result = context.GetMetadata<OrchestrationExecutionResultMetadata>(OrchestrationMetadataConstants.OrchestrationExecutionResultMetadataKey);
            replies.Enqueue((message.TaskExecutionId, result.Succeeded, result.ErrorCode));
            received.TrySetResult();
            return Task.CompletedTask;
        });
        Krackend.Sagas.Orchestrations.Client.Messaging.Pigeon.ServiceCollectionExtensions.AddPigeon(services.AddKrackendOrchestrationsClient());
        await using var provider = services.BuildServiceProvider();
        Assert.DoesNotContain(provider.GetServices<IConsumeDecisionObserver>(),
            observer => observer.GetType().Name == "KrackendPigeonConsumeDecisionObserver");
        var hosts = provider.GetServices<IHostedService>().ToArray();
        foreach (var host in hosts) await host.StartAsync(CancellationToken.None);
        try
        {
            async Task Publish(string topic, string task)
            {
                using var scope = provider.CreateScope();
                scope.ServiceProvider.GetRequiredService<IOrchestrationMessageMetadataSetter>().Set(new()
                {
                    SagaId = "saga", OrchestrationInstanceId = "instance", TaskExecutionId = task, Attempt = 1,
                    ReplyAddress = new() { Transport = OrchestrationTransportNames.Messaging,
                        SettingsPayload = "{\"topic\":\"krackend.test.reject.reply\",\"version\":\"1.0.0\"}" }
                });
                await scope.ServiceProvider.GetRequiredService<IProducer>().PublishAsync(new JsonObject { ["request"] = task }, topic);
            }
            if (concurrent) await Task.WhenAll(Publish(EnabledTopic, "enabled-task"), Publish(PassiveTopic, "passive-task"));
            else { await Publish(EnabledTopic, "enabled-task"); await Publish(PassiveTopic, "passive-task"); }
            await completed.Both.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await received.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var reply = Assert.Single(replies);
            Assert.Equal("enabled-task", reply.Task); Assert.False(reply.Succeeded);
            Assert.Equal(typed ? "test.rejected" : "Pigeon.Consume.Rejected", reply.Error);
            Assert.Equal(0, executions);
        }
        finally { foreach (var host in hosts.Reverse()) await host.StopAsync(CancellationToken.None); }
    }

    private sealed class Rejector(bool typed, bool concurrent) : IConsumeDecisionInterceptor
    {
        private int _entered;
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<PigeonConsumeDecisionResult> InterceptAsync(ConsumeContext context, CancellationToken cancellationToken = default)
        {
            if (context.Topic is not (EnabledTopic or PassiveTopic)) return PigeonConsumeDecisionResult.Continue;
            if (concurrent)
            {
                if (Interlocked.Increment(ref _entered) == 2) _both.TrySetResult();
                await _both.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return new(PigeonConsumeDecision.Reject, "rejected") { Outcome = typed ? new()
            { Kind = PigeonConsumeOutcomeKind.Rejected, Failure = new() { Code = "test.rejected", IsRetryable = false } } : null };
        }
    }

    private sealed class CompletionProbe : IConsumeDecisionObserver
    {
        private int _count;
        public TaskCompletionSource Both { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask ObserveAsync(ConsumeDecisionObservation observation, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _count) == 2) Both.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
