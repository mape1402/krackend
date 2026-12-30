namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Storage;
using Krackend.Sagas.Orchestrations.Runtime.Api;
using Krackend.Sagas.Orchestrations.Runtime.ButterMorph.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.Engine;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Artifacts;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Dispatching;
using Krackend.Sagas.Orchestrations.Runtime.Engine.Recovery;
using Krackend.Sagas.Orchestrations.Runtime.Operations;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework;
using Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.Tests.Runtime.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

public sealed partial class TriggerPortRuntimeTests
{
    [Fact]
    public async Task LinkedRuntimeOperationsDenyAuthenticatedUsersWithoutExplicitPolicies()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("runtime-test")
            .AddScheme<AuthenticationSchemeOptions, RuntimeTestAuthentication>("runtime-test", _ => { });
        builder.Services.AddAuthorization();
        var receiver = Substitute.For<ILinkedOrchestrationReceiver>();
        var operations = Substitute.For<IChildCompensationOperations>();
        builder.Services.AddSingleton(receiver).AddSingleton(operations);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapKrackendOrchestrationsRuntimeApi();
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", "operator-test");
        using var command = await client.PostAsJsonAsync("/api/v1/runtime/linked-commands", new RemoteCommand());
        using var compensation = await client.PostAsJsonAsync($"/api/v1/runtime/instances/{Id.New()}/force-child-compensation",
            new { Reason = "Operator request" });
        Assert.Equal(HttpStatusCode.Forbidden, command.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, compensation.StatusCode);
        Assert.Empty(receiver.ReceivedCalls());
        Assert.Empty(operations.ReceivedCalls());
    }

    private sealed class RemoteChildSelector : ILinkedOrchestrationRouteSelector
    {
        public string SelectNode(OrchestrationCallArtifact call) => "child-node";
    }

    private sealed class RuntimeTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var token = Request.Headers.Authorization.ToString();
            if (token is not ("Bearer runtime-test" or "Bearer operator-test"))
                return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new(ClaimTypes.Name, token == "Bearer operator-test" ? "operator-user" : "source-node") };
            if (token == "Bearer operator-test") claims.Add(new("permission", "compensate-child"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(
                new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }

    private sealed class ReceiverLog : ILoggerProvider, ILogger
    {
        public string Last { get; private set; } = "";
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format)
        {
            if (level >= LogLevel.Warning) Last = error?.ToString() ?? format(state, error);
        }
        public void Dispose() { }
    }

    private sealed class RecordingHttpHandler : DelegatingHandler
    {
        public string LastError { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode) LastError = await response.Content.ReadAsStringAsync(cancellationToken);
                return response;
            }
            catch (Exception error) { LastError = error.ToString(); throw; }
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true, true)]
    public async Task TwoRuntimeHostsRoutePinnedChildrenAndEnforceTheRemotePolicy(bool succeeds, bool allowRemote, bool forceChild = false)
    {
        await using var database = new SqliteConnection($"Data Source={Id.New()};Mode=Memory;Cache=Shared;Default Timeout=5");
        await database.OpenAsync();
        var parent = Build(true);
        var trigger = parent.TriggerBindings.Single().Id;
        var task = parent.StageDefinitions.Single(s => s.Key == "b").TaskDefinitions.Single();
        var worker = Work("remote-worker") with { Compensation = Undo("remote-worker") };
        var stage = Scope("remote-stage", worker);
        var entry = new CallableEntryArtifact(Id.New(), stage.Id, Schema, Schema, [parent.OrchestrationDefinitionId]);
        var graph = new TriggerPathGraphArtifact([stage.Id, worker.Id], [new(stage.Id, worker.Id)], [])
        {
            CallableEntries = [entry], Terminals = [new(worker.Id, TriggerPathTerminalOutcome.Success)]
        };
        var child = Build(false) with
        {
            Key = "remote-child", TriggerBindings = [], StageDefinitions = [stage], TriggerPathGraph = graph,
            TriggerEventPlans = [TriggerEventGraph.Expand(graph.WithCommandPaths(), entry.Id, [stage.Id], [(worker.Id, stage.Id)]).Freeze()]
        };
        parent = parent with
        {
            TriggerPathGraph = parent.TriggerPathGraph with
            {
                Calls = [new(task.Id, child.OrchestrationDefinitionId, child.OrchestrationVersionId,
                    child.Version, child.Checksum.Value, entry.Id, AllowCrossNode: allowRemote)]
            },
            StageDefinitions = parent.StageDefinitions.Select(s => s with
            {
                TaskDefinitions = s.TaskDefinitions.Select(t => t with { OnErrorPolicy = OnErrorPolicy.StopAndCompensate }).ToArray()
            }).ToArray()
        };
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var logs = new ReceiverLog();
        builder.Logging.AddProvider(logs);
        builder.Services.AddAuthentication("runtime-test")
            .AddScheme<AuthenticationSchemeOptions, RuntimeTestAuthentication>("runtime-test", _ => { });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("linked", policy => policy.RequireAuthenticatedUser());
            options.AddPolicy("force-child", policy => policy.RequireClaim("permission", "compensate-child"));
        });
        builder.Services.AddKrackendOrchestrationsRuntime();
        builder.Services.AddKrackendOrchestrationsRuntimeButterMorph();
        var resultFault = new CallbackFault { Armed = forceChild };
        builder.Services.AddScoped<SagaEngine>();
        builder.Services.Replace(ServiceDescriptor.Scoped<ISagaEngine>(provider =>
            new CallbackFaultEngine(provider.GetRequiredService<SagaEngine>(), resultFault)));
        builder.Services.AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator());
        builder.Services.AddOrchestratorRuntimeStorageEntityFramework(options => options.UseSqlite(database.ConnectionString));
        builder.Services.Configure<LinkedOrchestrationOptions>(options => options.NodeKey = "child-node");
        builder.Services.AddSingleton<RecordingRemoteCommandDispatcher>();
        builder.Services.Replace(ServiceDescriptor.Scoped<IRemoteCommandDispatcher, LinkedRecordingDispatcher>());
        foreach (var service in builder.Services.Where(service => service.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService) &&
            service.ImplementationType?.Namespace?.StartsWith("Krackend.Sagas.Orchestrations.Runtime", StringComparison.Ordinal) == true).ToArray())
            builder.Services.Remove(service);
        await using var destination = builder.Build();
        destination.UseDeveloperExceptionPage();
        destination.UseAuthentication();
        destination.UseAuthorization();
        destination.MapKrackendOrchestrationsRuntimeApi(options =>
        {
            options.Authorization.LinkedCallsPolicy = "linked";
            options.Authorization.ForceChildCompensationPolicy = "force-child";
        });
        await using (var initialization = destination.Services.CreateAsyncScope())
            await initialization.ServiceProvider.GetRequiredService<RuntimeDbContext>().Database.EnsureCreatedAsync();
        await destination.StartAsync();
        using var client = destination.GetTestClient();
        using var denied = await client.PostAsJsonAsync("/api/v1/runtime/linked-commands", new RemoteCommand());
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        var http = new RecordingHttpHandler { InnerHandler = destination.GetTestServer().CreateHandler() };
        using var source = await MessagingEngineHarness.CreateAsync(parent, services =>
        {
            services.AddKrackendOrchestrationsRuntimeButterMorph().AddSingleton<IOrchestrationArtifactMigrator>(new DefaultOrchestrationArtifactMigrator());
            services.AddOrchestratorRuntimeStorageEntityFramework(options => options.UseSqlite(database.ConnectionString));
            services.Configure<LinkedOrchestrationOptions>(options =>
            {
                options.NodeKey = "source-node";
                options.Nodes["child-node"] = "http://localhost/api/v1/runtime/linked-commands";
            });
            services.AddSingleton<ILinkedOrchestrationRouteSelector, RemoteChildSelector>();
            services.AddHttpClient(LinkedOrchestrationOptions.ClientName, http =>
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "runtime-test"))
                .ConfigurePrimaryHttpMessageHandler(() => http);
            services.AddSingleton<RecordingRemoteCommandDispatcher>();
            services.Replace(ServiceDescriptor.Scoped<IRemoteCommandDispatcher, LinkedRecordingDispatcher>());
        }, provider => provider.GetRequiredService<RuntimeDbContext>().Database.EnsureCreatedAsync());
        var childId = await MessagingEngineHarness.SeedArtifactAsync(source.Services, child);
        resultFault.Parent = source.ArtifactId.ToString();
        await MessagingEngineHarness.SeedBackchannelAsync(source.Services, childId, child);
        var sourceCommands = source.Services.GetRequiredService<RecordingRemoteCommandDispatcher>();
        var childCommands = destination.Services.GetRequiredService<RecordingRemoteCommandDispatcher>();
        var startKey = $"cross-node:{Id.New()}";
        await source.Engine.StartOrchestrationAsync(new StartIntent
        {
            ArtifactId = source.ArtifactId.ToString(), IngressConfigurationKey = $"trigger:{trigger}", StartIdempotencyKey = startKey,
            MessageMetadata = new OrchestrationMessageMetadata(), Payload = new JsonObject { ["value"] = "remote" }
        });
        if (!allowRemote)
        {
            try { await Eventually(async () => (await ReadParent()).Status == OrchestrationInstanceStatus.Compensated); }
            catch (Xunit.Sdk.XunitException)
            {
                var owner = await ReadParent();
                Assert.Fail($"{owner.Status}: {owner.ErrorSummary}");
            }
            Assert.Empty(childCommands.Commands);
            return;
        }
        await Eventually(() => Task.FromResult(sourceCommands.Commands.Any(c => c.TaskKey == task.Key)));
        var call = sourceCommands.Commands.First(c => c.TaskKey == task.Key);
        Assert.Equal("child-node", LinkedOrchestrationCommand.Read(call).TargetNode);
        try
        {
            await Eventually(async () =>
            {
                if (childCommands.Commands.Any(c => c.TaskKey == worker.Key)) return true;
                // No recovery hosted service is running in either fixture. Drive the
                // source outbox as the production recovery loop would after a lease
                // or publication acknowledgement is lost.
                await using var retry = source.Provider.CreateAsyncScope();
                await retry.ServiceProvider.GetRequiredService<IOrchestrationDispatchRecoveryCoordinator>()
                    .RecoverDispatchAsync(new Id(Ulid.Parse(call.DispatchId)));
                return childCommands.Commands.Any(c => c.TaskKey == worker.Key);
            });
        }
        catch (Xunit.Sdk.XunitException)
        {
            var owner = await ReadParent();
            await using var failure = source.Provider.CreateAsyncScope();
            var attempt = await failure.ServiceProvider.GetRequiredService<ITaskExecutionAttemptRepository>()
                .GetById(new Id(Ulid.Parse(call.TaskExecutionAttemptId)));
            var delivery = await failure.ServiceProvider.GetRequiredService<ITaskDispatchRepository>()
                .GetById(new Id(Ulid.Parse(call.DispatchId)));
            var linked = await failure.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .TryGetByStartIdempotencyKey(LinkedOrchestrationCommand.Read(call).StartKey);
            Assert.Fail($"{owner.Status}: {owner.ErrorSummary}. Attempt {attempt.Status}: {attempt.ErrorMessage}. " +
                $"Child {linked?.Status}: {linked?.ErrorSummary}. Delivery {delivery.DispatchStatus}, sent {delivery.SentOnUtc}: " +
                $"{delivery.FailureReason} {delivery.Metadata.GetValueOrDefault("Runtime.Delivery.LastEnqueueFailure")}. " +
                $"HTTP {http.LastError}. Receiver {logs.Last}");
        }
        var other = sourceCommands.Commands.Single(c => c.TaskKey == "left");
        await using (var scope = source.Provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISagaEngine>().OrchestrateAsync(new ForwardIntent
            {
                ArtifactId = source.ArtifactId.ToString(), MessageMetadata = other.MessageMetadata,
                Payload = new JsonObject { ["value"] = "left" }, ExecutionResultMetadata = new() { Succeeded = succeeds }
            });
        if (succeeds)
        {
            var response = childCommands.Commands.Single(c => c.TaskKey == worker.Key);
            await using (var scope = destination.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<ISagaEngine>().OrchestrateAsync(new ForwardIntent
                {
                    ArtifactId = childId.ToString(), MessageMetadata = response.MessageMetadata,
                    Payload = new JsonObject { ["value"] = "child" }, ExecutionResultMetadata = new() { Succeeded = true }
                });
            if (forceChild)
            {
                var childInstance = response.OrchestrationInstanceId;
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "runtime-test");
                using var forbidden = await client.PostAsJsonAsync($"/api/v1/runtime/instances/{childInstance}/force-child-compensation",
                    new { reason = "Recover the completed child" });
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "operator-test");
                using var accepted = await client.PostAsJsonAsync($"/api/v1/runtime/instances/{childInstance}/force-child-compensation",
                    new { reason = "Recover the completed child" });
                Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
                await Eventually(async () =>
                {
                    await using var scope = destination.Services.CreateAsyncScope();
                    return (await scope.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                        .GetById(new Id(Ulid.Parse(childInstance)))).Status == OrchestrationInstanceStatus.Compensated;
                });
                await using var audit = destination.Services.CreateAsyncScope();
                var events = await audit.ServiceProvider.GetRequiredService<IExecutionTransitionRepository>()
                    .GetByInstanceId(new Id(Ulid.Parse(childInstance)));
                var forced = Assert.Single(events, e => e.TransitionType == "ChildCompensationForced");
                Assert.Equal("operator-user", forced.Payload["Actor"]!.GetValue<string>());
                Assert.Equal("Recover the completed child", forced.Payload["Reason"]!.GetValue<string>());
                resultFault.Armed = false;
            }
            await using var recovery = source.Provider.CreateAsyncScope();
            await recovery.ServiceProvider.GetRequiredService<IOrchestrationDispatchRecoveryCoordinator>()
                .RecoverDispatchAsync(new Id(Ulid.Parse(call.DispatchId)));
        }
        var expected = succeeds && !forceChild ? OrchestrationInstanceStatus.Completed : OrchestrationInstanceStatus.Compensated;
        async Task<bool> DrainParent()
        {
            var owner = await ReadParent();
            if (owner.Status == expected) return true;
            await using var retry = source.Provider.CreateAsyncScope();
            if (owner.Status == OrchestrationInstanceStatus.Compensating)
            {
                var pending = await retry.ServiceProvider.GetRequiredService<ICompensationExecutionRepository>()
                    .GetByInstanceId(owner.Id);
                foreach (var compensation in pending.Where(row => row.Status is "Pending" or "Dispatching"))
                    await retry.ServiceProvider.GetRequiredService<IOrchestrationCompensationRecoveryCoordinator>()
                        .RecoverCompensationAsync(compensation.Id);
            }
            else if (owner.Status == OrchestrationInstanceStatus.Running)
                await retry.ServiceProvider.GetRequiredService<IOrchestrationDispatchRecoveryCoordinator>()
                    .RecoverDispatchAsync(new Id(Ulid.Parse(call.DispatchId)));
            return (await ReadParent()).Status == expected;
        }
        try { await Eventually(DrainParent); }
        catch (Xunit.Sdk.XunitException)
        {
            var owner = await ReadParent();
            await using var failure = source.Provider.CreateAsyncScope();
            var compensations = await failure.ServiceProvider.GetRequiredService<ICompensationExecutionRepository>()
                .GetByInstanceId(owner.Id);
            var taskRows = await failure.ServiceProvider.GetRequiredService<ITaskExecutionRepository>().GetByInstanceId(owner.Id);
            var linked = await failure.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .TryGetByStartIdempotencyKey(LinkedOrchestrationCommand.Read(call).StartKey);
            Assert.Fail($"Parent {owner.Status}: {owner.ErrorSummary}; child {linked?.Status}: {linked?.ErrorSummary}. " +
                $"Tasks {string.Join(", ", taskRows.Select(row => $"{row.TaskKey}={row.Status}"))}. " +
                $"Compensations {string.Join(", ", compensations.Select(row => $"{row.Status}: {row.ErrorMessage}"))}. " +
                $"HTTP {http.LastError}. Receiver {logs.Last}");
        }
        Assert.Single(childCommands.Commands, c => c.TaskKey == worker.Key && c.MessageMetadata.CompensationExecutionId is null);

        async Task<OrchestrationInstance> ReadParent()
        {
            await using var scope = source.Provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IOrchestrationInstanceRepository>()
                .TryGetByStartIdempotencyKey(startKey);
        }
    }
}
