using Krackend.Sagas.Orchestrations.Runtime.Ingress;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;
using System.Text.Json.Nodes;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine
{
    /// <summary>
    /// Describes a request to promote an ingress payload into a new orchestration instance.
    /// </summary>
    public class StartIntent
    {
        internal IReadOnlyList<Dispatching.LinkedCallAncestor> CallAncestors { get; init; }

        internal Dispatching.LinkedOrchestrationCommand ParentCall { get; init; }

        /// <summary>Gets whether this operation may wait for a busy instance lease.</summary>
        public bool WaitForInstanceLease { get; init; } = true;

        /// <summary>
        /// Gets the runtime artifact id used to resolve the orchestration definition.
        /// </summary>
        public string ArtifactId { get; init; }

        /// <summary>
        /// Gets the projected ingress configuration key that accepted the trigger.
        /// </summary>
        public string IngressConfigurationKey { get; init; }

        /// <summary>
        /// Gets the business payload that starts the orchestration.
        /// </summary>
        public JsonNode Payload { get; init; }

        /// <summary>
        /// Gets or sets the transport that received the trigger payload.
        /// </summary>
        public IngressTransport IngressTransport { get; set; }

        /// <summary>
        /// Gets the orchestration message metadata received with the trigger payload.
        /// </summary>
        public OrchestrationMessageMetadata MessageMetadata { get; init; }

        /// <summary>
        /// Gets the stable key used to make trigger promotion idempotent across durable action retries.
        /// </summary>
        public string StartIdempotencyKey { get; init; }

        /// <summary>
        /// Gets the propagation metadata received with the trigger payload.
        /// </summary>
        public OrchestrationPropagationMetadata PropagationMetadata { get; init; }
    }
}
