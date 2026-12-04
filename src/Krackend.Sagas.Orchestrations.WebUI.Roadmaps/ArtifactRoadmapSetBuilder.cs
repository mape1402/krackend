namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

using Krackend.Sagas.Orchestrations.Abstractions.Artifacts;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using System.Text.Json;

/// <summary>
/// Builds forward and compensation roadmap views from one immutable artifact.
/// </summary>
public sealed class ArtifactRoadmapSetBuilder
{
    private readonly ArtifactRoadmapBuilder _forwardBuilder;
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Creates a roadmap-set builder with the default forward roadmap builder.</summary>
    public ArtifactRoadmapSetBuilder()
        : this(new ArtifactRoadmapBuilder())
    {
    }

    /// <summary>Creates a roadmap-set builder from the existing shared forward builder.</summary>
    public ArtifactRoadmapSetBuilder(ArtifactRoadmapBuilder forwardBuilder)
        => _forwardBuilder = forwardBuilder ?? throw new ArgumentNullException(nameof(forwardBuilder));

    /// <summary>Deserializes an artifact and builds both views.</summary>
    public OrchestrationRoadmapSet Build(string artifactJson)
    {
        if (string.IsNullOrWhiteSpace(artifactJson))
        {
            throw new InvalidOperationException("The artifact payload is empty.");
        }

        var artifact = JsonSerializer.Deserialize<OrchestrationArtifact>(artifactJson, SerializerOptions)
            ?? throw new InvalidOperationException("The artifact payload is not an orchestration artifact.");
        return Build(artifact);
    }

    /// <summary>Builds both views and their optional cross-view relations.</summary>
    public OrchestrationRoadmapSet Build(OrchestrationArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var forward = _forwardBuilder.Build(artifact);
        return Build(forward, artifact.CompensationPlan, artifact.Version.ToString(), artifact.Name);
    }

    /// <summary>Combines an already-built forward preview with an optional compensation artifact.</summary>
    public OrchestrationRoadmapSet Build(
        OrchestrationRoadmap forward,
        CompensationPlanArtifact? compensationPlan,
        string version,
        string title)
    {
        ArgumentNullException.ThrowIfNull(forward);
        if (compensationPlan is null)
        {
            return new OrchestrationRoadmapSet(forward, EmptyCompensation(version, title), []);
        }

        var compensation = BuildCompensation(version, title, compensationPlan);
        var forwardNodes = forward.Document.Nodes.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var compensationNodes = compensation.Document.Nodes.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var relations = compensationPlan.Relations
            .Select(relation =>
            {
                var forwardNodeId = relation.ForwardElementType == ForwardElementType.Trigger
                    ? $"trigger-{relation.ForwardElementId}"
                    : $"task-{relation.ForwardElementId}";
                var compensationNodeId = $"task-{relation.CompensationTaskId}";
                return forwardNodes.TryGetValue(forwardNodeId, out var forwardNode) &&
                       compensationNodes.TryGetValue(compensationNodeId, out var compensationNode)
                    ? new OrchestrationRoadmapRelation(
                        forwardNodeId,
                        compensationNodeId,
                        forwardNode.Title,
                        compensationNode.Title)
                    : null;
            })
            .Where(x => x is not null)
            .Cast<OrchestrationRoadmapRelation>()
            .ToArray();

        return new OrchestrationRoadmapSet(
            AttachRelations(forward, relations, forwardSide: true),
            AttachRelations(compensation, relations, forwardSide: false),
            relations);
    }

    private OrchestrationRoadmap BuildCompensation(
        string version,
        string title,
        CompensationPlanArtifact plan)
    {
        var synthetic = new OrchestrationArtifact(
            Id.New(),
            Id.New(),
            "compensation-preview",
            string.IsNullOrWhiteSpace(title) ? "Compensation" : title,
            "preview",
            ParseVersion(version),
            new Checksum("preview"),
            Array.Empty<TriggerBindingArtifact>(),
            Array.Empty<VariableDefinitionArtifact>(),
            plan.StageDefinitions.Select(stage => new StageArtifact(
                stage.Id,
                stage.Key,
                stage.Name,
                stage.Order,
                stage.IsEnabled,
                stage.ExecutionCondition,
                stage.TaskDefinitions.Select(MapTask).ToArray(),
                stage.ParallelGroups,
                stage.BranchRules,
                stage.Description)).ToArray());
        var roadmap = _forwardBuilder.Build(synthetic);
        return roadmap with
        {
            Document = roadmap.Document with
            {
                Title = $"{title} compensation",
                Summary = "Independent compensation path deployed with this artifact.",
            },
        };
    }

    private static TaskArtifact MapTask(CompensationTaskArtifact task)
        => new(
            task.Id,
            task.Key,
            task.Name,
            task.Order,
            task.Notes,
            task.Kind,
            task.ExecutionMode,
            task.ParallelGroupId,
            task.ExecutionCondition,
            task.Transformation,
            task.Configuration,
            task.RetryPolicy,
            task.TimeoutPolicy,
            task.OnErrorPolicy,
            null,
            task.DispatchType,
            task.IsEnabled);

    private static OrchestrationRoadmap AttachRelations(
        OrchestrationRoadmap roadmap,
        IReadOnlyList<OrchestrationRoadmapRelation> relations,
        bool forwardSide)
    {
        var byNode = relations
            .GroupBy(x => forwardSide ? x.ForwardNodeId : x.CompensationNodeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.OrdinalIgnoreCase);
        var nodes = roadmap.Document.Nodes.Select(node =>
        {
            if (!byNode.TryGetValue(node.Id, out var nodeRelations))
            {
                return node;
            }

            var data = new Dictionary<string, string?>(node.Data, StringComparer.OrdinalIgnoreCase)
            {
                [forwardSide ? "Related compensation" : "Related forward elements"] = string.Join(", ",
                    nodeRelations.Select(x => forwardSide ? x.CompensationLabel : x.ForwardLabel)),
            };
            return node with { Data = data };
        }).ToArray();
        return roadmap with { Document = roadmap.Document with { Nodes = nodes } };
    }

    private static OrchestrationRoadmap EmptyCompensation(string version, string title)
        => new(
            new OrchestrationRoadmapDocument(
                1,
                Array.Empty<OrchestrationRoadmapNode>(),
                Array.Empty<OrchestrationRoadmapEdge>(),
                version ?? string.Empty,
                $"{title} compensation",
                "This artifact has no explicit compensation plan."),
            0,
            0,
            0,
            0,
            0);

    private static SemanticVersion ParseVersion(string value)
    {
        var parts = (value ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && int.TryParse(parts[0], out var major) &&
               int.TryParse(parts[1], out var minor) && int.TryParse(parts[2], out var patch)
            ? new SemanticVersion(major, minor, patch)
            : new SemanticVersion(0, 0, 0);
    }
}
