using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Client.Publishing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Mule;
using Pigeon.Messaging;
using Pigeon.Messaging.Contracts;
using Pigeon.Messaging.Consuming.Dispatching;
using Pigeon.Messaging.Producing;
using SquirrelBox;
using SquirrelBox.InMemory;
using SquirrelBox.Messaging;
using SquirrelBox.Messaging.Pigeon;
using SquirrelBox.Mule;

/// <summary>Exercises the matched Krackend and SquirrelBox source cohort.</summary>
public sealed class ResponseReplayTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CompletedDeliveryReplaysOriginalResponseWithDuplicateRouting(bool nullResponse, bool deferred)
    {
        var services = new ServiceCollection();
        services.AddSquirrelBox().UseInMemory();
        services.AddSquirrelBoxMessaging(options => options.ScanAssemblyContaining<ReplayPolicy>());
        var scheduler = Substitute.For<IInboxMuleScheduler>();
        services.AddSingleton(scheduler);
        var envelopes = Substitute.For<IPigeonConsumeEnvelopeFactory>();
        envelopes.Create(Arg.Any<ConsumeContext>()).Returns(call =>
        {
            var delivery = call.Arg<ConsumeContext>();
            return new PigeonConsumeEnvelope
            {
                Topic = delivery.Topic, Version = delivery.MessageVersion, Subscription = delivery.Subscription,
                PayloadType = delivery.MessageType.AssemblyQualifiedName,
                Payload = JsonSerializer.SerializeToUtf8Bytes(delivery.Message), CreatedOnUtc = DateTimeOffset.UtcNow,
                Metadata = new Dictionary<string, string>(delivery.RawMetadata, StringComparer.OrdinalIgnoreCase)
            };
        });
        services.AddSingleton(envelopes);
        services.AddSingleton(Options.Create(new SquirrelBoxPigeonOptions
        {
            ExecutionModeResolver = _ => deferred ? InboxExecutionMode.Deferred : InboxExecutionMode.Inline
        }));
        using var provider = services.BuildServiceProvider();
        var message = new MessageScope();
        var result = new ResultScope();
        var propagation = new PropagationScope();
        ConsumeContext current = null!;
        var contextAccessor = Substitute.For<IConsumeContextAccessor>();
        contextAccessor.ConsumeContext.Returns(_ => current);
        var serializer = Substitute.For<ISerializer>();
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        serializer.Serialize(Arg.Any<object>()).Returns(call => JsonSerializer.Serialize(call.Arg<object>(), jsonOptions));
        var callbacks = new List<(string Body, string Topic, int Attempt, bool Succeeded, string Status)>();
        var producer = Substitute.For<IProducer>();
        producer.PublishAsync(Arg.Any<object>(), Arg.Any<string>(), Arg.Any<SemanticVersion>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                callbacks.Add((JsonSerializer.Serialize(call.Arg<object>(), jsonOptions), call.Arg<string>(),
                    message.Value.Attempt, result.Value.Succeeded, result.Value.Status));
                return ValueTask.CompletedTask;
            });
        var settingsSerializer = CreateInternal("DefaultMessagingReplyAddressSettingsSerializer");
        var publisher = (IOrchestrationClientPublisher)CreateInternal("PigeonOrchestrationClientPublisher",
            producer, settingsSerializer, result, contextAccessor, serializer);
        var completionPublisher = CreateInternal("KrackendPigeonConsumeDecisionObserver",
            publisher, message, message, result, result, propagation, propagation, NullLoggerFactory.Instance);
        var observer = (IConsumeDecisionObserver)CreateInternal("KrackendPigeonReplayDecisionObserver", completionPublisher);
        var handlerCount = 0;
        var firstMetadata = Metadata(1, "first.reply");
        var completed = DateTime.UtcNow.AddMinutes(-1);
        async ValueTask PublishResponse(ConsumeContext delivery, CancellationToken cancellationToken)
        {
            handlerCount++;
            message.Set(firstMetadata);
            result.Set(new OrchestrationExecutionResultMetadata
            {
                Succeeded = true, Status = "Succeeded", CompletedOnUtc = completed
            });
            await publisher.PublishAsync(nullResponse ? null! : new { OrderId = "order-7", Amount = 42.5m }, firstMetadata.ReplyAddress, cancellationToken);
        }
        string firstTrace;
        using (var scope = provider.CreateScope())
        {
            current = Context(scope.ServiceProvider, firstMetadata);
            var inbox = scope.ServiceProvider.GetRequiredService<IInboxService>();
            System.Ulid entryId = default;
            PigeonConsumeEnvelope scheduled = null!;
            scheduler.EnqueueCurrentAsync(Arg.Any<ActionKey>(), Arg.Any<PigeonConsumeEnvelope>(),
                Arg.Any<Action<EnqueueOptions>>(), Arg.Any<CancellationToken>()).Returns(call =>
                {
                    entryId = inbox.Current!.Entry.Id;
                    scheduled = call.Arg<PigeonConsumeEnvelope>();
                    return ValueTask.FromResult(global::Mule.Ulid.NewUlid());
                });
            var decision = ActivatorUtilities.CreateInstance<SquirrelBoxPigeonDecisionInterceptor>(scope.ServiceProvider);
            var execution = ActivatorUtilities.CreateInstance<SquirrelBoxPigeonExecutionInterceptor>(scope.ServiceProvider);
            Assert.Equal(deferred ? PigeonConsumeDecision.Defer : PigeonConsumeDecision.Continue,
                (await decision.InterceptAsync(current)).Decision);
            SquirrelBoxMessageMetadata.TryReadFrom(current.ReplyMetadata, out var identity);
            firstTrace = identity.Metadata.TraceId;
            if (deferred)
            {
                var invoker = new ReplayInvoker(async (_, cancellationToken) =>
                {
                    current = Context(scope.ServiceProvider, firstMetadata, ConsumeExecutionSource.DeferredReplay);
                    Assert.Equal(PigeonConsumeDecision.Continue, (await decision.InterceptAsync(current)).Decision);
                    await execution.InvokeAsync(current, PublishResponse, cancellationToken);
                });
                var action = new SquirrelBoxPigeonMuleAction(inbox, invoker);
                var durable = new DurableAction
                {
                    Key = SquirrelBoxPigeonMuleActionKeys.ConsumeKey,
                    Metadata = JsonSerializer.Serialize(new Dictionary<string, string>
                    {
                        [SquirrelBoxMuleMetadata.InboxEntryId] = entryId.ToString()
                    })
                };
                await action.ExecuteAsync(new MuleActionContext<PigeonConsumeEnvelope>(durable, scope.ServiceProvider, scheduled), CancellationToken.None);
                Assert.Equal(InboxStatus.Completed, (await inbox.GetAsync(entryId)).Status);
            }
            else
                await execution.InvokeAsync(current, PublishResponse);
        }

        using (var scope = provider.CreateScope())
        {
            var duplicateMetadata = Metadata(3, "duplicate.reply");
            current = Context(scope.ServiceProvider, duplicateMetadata);
            var decision = ActivatorUtilities.CreateInstance<SquirrelBoxPigeonDecisionInterceptor>(scope.ServiceProvider);
            var duplicate = await decision.InterceptAsync(current);
            Assert.Equal(PigeonConsumeDecision.AckAndSkip, duplicate.Decision);
            Assert.Equal(PigeonConsumeOutcomeKind.AlreadyProcessed, duplicate.Outcome.Kind);
            SquirrelBoxMessageMetadata.TryReadFrom(duplicate.Metadata, out var identity);
            Assert.NotEqual(firstTrace, identity.Metadata.TraceId);
            foreach (var item in duplicate.Metadata) current.ReplyMetadata[item.Key] = item.Value;
            await observer.ObserveAsync(new ConsumeDecisionObservation(current, duplicate), CancellationToken.None);
        }

        Assert.Equal(1, handlerCount);
        Assert.Equal(2, callbacks.Count);
        Assert.Equal(callbacks[0].Body, callbacks[1].Body);
        Assert.Equal("first.reply", callbacks[0].Topic);
        Assert.Equal("duplicate.reply", callbacks[1].Topic);
        Assert.Equal(3, callbacks[1].Attempt);
        Assert.True(callbacks[1].Succeeded);
        Assert.Equal("AlreadyProcessed", callbacks[1].Status);
        Assert.Equal(completed, result.Value.CompletedOnUtc);
        if (!nullResponse)
        {
            using var payload = JsonDocument.Parse(callbacks[1].Body);
            Assert.Equal("order-7", payload.RootElement.GetProperty("orderId").GetString());
            Assert.Equal(42.5m, payload.RootElement.GetProperty("amount").GetDecimal());
        }
    }

    private static object CreateInternal(string name, params object[] arguments) => Activator.CreateInstance(
        typeof(Krackend.Sagas.Orchestrations.Client.Messaging.Pigeon.ServiceCollectionExtensions).Assembly.GetType(
            "Krackend.Sagas.Orchestrations.Client.Messaging.Pigeon." + name, true)!,
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, arguments, null)!;

    private sealed class ReplayInvoker(Func<PigeonConsumeEnvelope, CancellationToken, ValueTask> invoke) : IPigeonConsumerInvoker
    {
        public ValueTask InvokeAsync(PigeonConsumeEnvelope envelope, CancellationToken cancellationToken = default)
            => invoke(envelope, cancellationToken);
    }

    private static ConsumeContext Context(IServiceProvider services, OrchestrationMessageMetadata metadata,
        ConsumeExecutionSource source = ConsumeExecutionSource.BrokerDelivery)
    {
        var raw = new Dictionary<string, string> { ["message-id"] = "business-delivery" };
        new SquirrelBoxMessageMetadata { Metadata = new SquirrelBoxMetadata { IdempotencyKey = "order-7" } }.WriteTo(raw);
        var context = new ConsumeContext
        {
            Services = services, Topic = "orders", Subscription = "billing", MessageVersion = SemanticVersion.Parse("1.0.0"), ExecutionSource = source,
            Message = new { Id = "order-7" }, MessageType = typeof(object), RawMetadata = raw
        };
        var cache = (ConcurrentDictionary<string, object>)typeof(ConsumeContext).GetField("_metadata", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(context)!;
        cache[OrchestrationMetadataConstants.OrchestrationMessageMetadataKey] = metadata;
        return context;
    }

    private static OrchestrationMessageMetadata Metadata(int attempt, string topic) => new()
    {
        SagaId = "saga-1", OrchestrationInstanceId = "instance-1", TaskExecutionId = "task-1", Attempt = attempt,
        ReplyAddress = new OrchestrationReplyAddress
        {
            Transport = OrchestrationTransportNames.Messaging,
            SettingsPayload = JsonSerializer.Serialize(new { topic, version = "1.0.0" })
        }
    };

    private sealed class MessageScope : IOrchestrationMessageMetadataAccessor, IOrchestrationMessageMetadataSetter
    {
        public OrchestrationMessageMetadata Value { get; private set; } = new();
        public OrchestrationMessageMetadata Get() => Value;
        public void Set(OrchestrationMessageMetadata value) => Value = value;
    }

    private sealed class ResultScope : IOrchestrationExecutionResultMetadataAccessor, IOrchestrationExecutionResultMetadataSetter
    {
        public OrchestrationExecutionResultMetadata Value { get; private set; } = new();
        public OrchestrationExecutionResultMetadata Get() => Value;
        public void Set(OrchestrationExecutionResultMetadata value) => Value = value;
        public void Clear() => Value = null!;
    }

    private sealed class PropagationScope : IOrchestrationPropagationMetadataAccessor, IOrchestrationPropagationMetadataSetter
    {
        public OrchestrationPropagationMetadata Get() => new();
        public void Set(OrchestrationPropagationMetadata value) { }
        public void Clear() { }
    }
}
