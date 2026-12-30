using System.Text.Json.Nodes;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.Abstractions.Runtime.Metadata;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Promotion
{
    /// <summary>
    /// Contains the data required to promote an ingress payload into an orchestration instance.
    /// </summary>
    public class PromotionRequest
    {
        internal IReadOnlyList<Dispatching.LinkedCallAncestor> CallAncestors { get; init; }

        internal Dispatching.LinkedOrchestrationCommand ParentCall { get; init; }

        /// <summary>
        /// Gets or sets the runtime artifact id used to resolve the orchestration definition.
        /// </summary>
        public string ArtifactId { get; set; }

        /// <summary>
        /// Gets or sets the projected ingress configuration key that accepted the trigger.
        /// </summary>
        public string IngressConfigurationKey { get; set; }

        /// <summary>
        /// Gets or sets the business payload that started the orchestration.
        /// </summary>
        public JsonNode Payload { get; set; }

        /// <summary>
        /// Gets or sets the orchestration message metadata received with the trigger.
        /// </summary>
        public OrchestrationMessageMetadata MessageMetadata { get; set; }

        /// <summary>
        /// Gets or sets the stable key used to make trigger promotion idempotent across durable action retries.
        /// </summary>
        public string StartIdempotencyKey { get; set; }

        /// <summary>
        /// Gets or sets the propagation metadata received with the trigger.
        /// </summary>
        public OrchestrationPropagationMetadata PropagationMetadata { get; set; }

        /// <summary>
        /// Gets the instance id reserved by the engine for the atomic start activation.
        /// </summary>
        internal Id? ProposedInstanceId { get; init; }
    }
}
