using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Krackend.Sagas.Orchestrations.WebUI.Roadmaps;

/// <summary>Renders one consistent read-only orchestration roadmap in every host.</summary>
[ViewComponent(Name = "OrchestrationRoadmap")]
public sealed class OrchestrationRoadmapViewComponent : ViewComponent
{
    private const decimal CardWidth = 220m;
    private const decimal CardHeight = 82m;
    private const decimal ConditionWidth = 154m;
    private const decimal ConditionHeight = 58m;
    private const decimal ConnectorWidth = 88m;
    private const decimal ConnectorHeight = 50m;
    private const decimal CanvasPadding = 72m;
    private const decimal StagePadding = 34m;
    private const decimal StageGap = 84m;
    private const decimal LaneGap = 34m;
    private const decimal FlowGap = 88m;
    private const decimal ConditionGap = 32m;
    private const decimal TriggerGap = 48m;
    private const decimal EntryTop = 76m;

    public IViewComponentResult Invoke(OrchestrationRoadmapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Roadmap);
        options.Id = string.IsNullOrWhiteSpace(options.Id) ? "orchestration-roadmap" : options.Id.Trim();

        var model = Build(options);
        if (options.CompensationRoadmap is not null)
        {
            var compensationOptions = new OrchestrationRoadmapOptions
            {
                Id = $"{options.Id}-compensation",
                Heading = "Compensation roadmap",
                Description = "Independent compensation path for this orchestration version.",
                DiagramTitle = "Compensation roadmap",
                DiagramSummary = "Select a compensation node to inspect its configuration.",
                AriaLabel = "Compensation roadmap",
                CssClass = options.CssClass,
                InitialZoom = options.InitialZoom,
                ShowLegend = options.ShowLegend,
                Size = options.Size,
                Roadmap = options.CompensationRoadmap,
                Relations = options.Relations,
            };
            model = model with { CompensationView = Build(compensationOptions) };
        }

        return View(model);
    }

    private static OrchestrationRoadmapViewModel Build(OrchestrationRoadmapOptions options)
    {

        var document = options.Roadmap.Document;
        if (document.Nodes.Count == 0)
            return new OrchestrationRoadmapViewModel(options, [], [], [], 720m, 320m);

        var nodeOrder = document.Nodes.Select((node, index) => (node.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.OrdinalIgnoreCase);
        var renderedNodes = new List<OrchestrationRoadmapRenderNode>(document.Nodes.Count);
        var groups = new List<OrchestrationRoadmapRenderGroup>();
        var triggers = document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Trigger)
            .OrderBy(node => nodeOrder[node.Id])
            .ToArray();
        var stages = document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Stage)
            .OrderBy(node => Number(node.Data.GetValueOrDefault("Order")))
            .ThenBy(node => nodeOrder[node.Id])
            .ToArray();

        var groupY = triggers.Length > 0 ? EntryTop + CardHeight + 116m : CanvasPadding;
        foreach (var stage in stages)
        {
            var children = document.Nodes
                .Where(node => string.Equals(node.ParentNodeId, stage.Id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => nodeOrder[node.Id])
                .ToArray();
            var layout = LayoutStage(stage, children, CanvasPadding, groupY);
            renderedNodes.AddRange(layout.Nodes);
            groups.Add(layout.Group);
            groupY += layout.Group.Height + StageGap;
        }

        var triggerContentWidth = triggers.Length == 0
            ? 0m
            : (triggers.Length * CardWidth) + ((triggers.Length - 1) * TriggerGap);
        var commonGroupWidth = Math.Max(720m, Math.Max(triggerContentWidth + (StagePadding * 2m),
            groups.Count == 0 ? 0m : groups.Max(group => group.Width)));

        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            groups[index] = group with { Width = commonGroupWidth };
            CenterStageEntrance(renderedNodes, group.StageNodeId, group.X, commonGroupWidth, nodeOrder);
        }

        if (triggers.Length > 0)
        {
            var triggerX = CanvasPadding + ((commonGroupWidth - triggerContentWidth) / 2m);
            for (var index = 0; index < triggers.Length; index++)
                renderedNodes.Add(RenderNode(triggers[index],
                    triggerX + (index * (CardWidth + TriggerGap)), EntryTop, CardWidth, CardHeight));
        }

        var positioned = renderedNodes.Select(node => node.Node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orphanY = Math.Max(groupY, EntryTop + CardHeight + StageGap);
        foreach (var orphan in document.Nodes.Where(node => !positioned.Contains(node.Id)))
        {
            var size = Dimensions(orphan);
            renderedNodes.Add(RenderNode(orphan, CanvasPadding, orphanY, size.Width, size.Height));
            orphanY += size.Height + StageGap;
        }

        var nodeMap = renderedNodes.ToDictionary(node => node.Node.Id, StringComparer.OrdinalIgnoreCase);
        var edges = RenderEdges(document.Edges, nodeMap);
        var canvasWidth = Math.Max(720m, Math.Max(commonGroupWidth + (CanvasPadding * 2m),
            renderedNodes.Max(node => node.X + node.Width) + CanvasPadding));
        var canvasHeight = Math.Max(360m, Math.Max(
            renderedNodes.Max(node => node.Y + node.Height),
            groups.Count == 0 ? 0m : groups.Max(group => group.Y + group.Height)) + CanvasPadding);
        return new OrchestrationRoadmapViewModel(options, groups, renderedNodes, edges, canvasWidth, canvasHeight);
    }

    private static StageLayout LayoutStage(OrchestrationRoadmapNode stage,
        IReadOnlyList<OrchestrationRoadmapNode> children, decimal frameX, decimal frameY)
    {
        var nodes = new List<OrchestrationRoadmapRenderNode>(children.Count + 1);
        var conditionChildren = children.Where(node => node.Kind == OrchestrationRoadmapNodeKind.Condition).ToArray();
        var stageConditions = conditionChildren.Where(node => Targets(node, stage.Id))
            .OrderBy(ConditionRank)
            .ToArray();
        var conditionsByTarget = conditionChildren
            .Where(node => !string.IsNullOrWhiteSpace(node.Data.GetValueOrDefault("Target node")))
            .GroupBy(node => node.Data.GetValueOrDefault("Target node")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(ConditionRank).ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var placedConditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var entryY = frameY + StagePadding;
        var entranceX = frameX + StagePadding;
        foreach (var condition in stageConditions)
        {
            nodes.Add(RenderNode(condition, entranceX, entryY, ConditionWidth, ConditionHeight));
            placedConditions.Add(condition.Id);
            entranceX += ConditionWidth + ConditionGap;
        }

        var stageY = entryY + (stageConditions.Length > 0 ? ConditionHeight + 42m : 0m);
        var stageNode = RenderNode(stage, frameX + StagePadding, stageY, CardWidth, CardHeight);
        nodes.Add(stageNode);

        var flowY = stageNode.Y + CardHeight + 74m;
        var cursorX = frameX + StagePadding;
        var flowChildren = children.Where(node => node.Kind != OrchestrationRoadmapNodeKind.Condition).ToArray();
        var flowBottom = flowY + CardHeight;

        decimal ConditionPrefix(OrchestrationRoadmapNode task)
            => conditionsByTarget.TryGetValue(task.Id, out var conditions)
                ? conditions.Length * (ConditionWidth + ConditionGap)
                : 0m;

        TaskBlock PlaceTask(OrchestrationRoadmapNode task, decimal startX, decimal taskY,
            decimal? reservedPrefix = null)
        {
            var prefix = ConditionPrefix(task);
            var taskOffset = Math.Max(prefix, reservedPrefix ?? prefix);
            var blockX = startX + taskOffset - prefix;
            if (conditionsByTarget.TryGetValue(task.Id, out var taskConditions))
            {
                foreach (var condition in taskConditions)
                {
                    nodes.Add(RenderNode(condition, blockX, taskY + ((CardHeight - ConditionHeight) / 2m),
                        ConditionWidth, ConditionHeight));
                    placedConditions.Add(condition.Id);
                    blockX += ConditionWidth + ConditionGap;
                }
            }

            nodes.Add(RenderNode(task, blockX, taskY, CardWidth, CardHeight));
            return new TaskBlock(taskOffset + CardWidth, taskY + CardHeight);
        }

        for (var index = 0; index < flowChildren.Length; index++)
        {
            var child = flowChildren[index];
            if (child.Kind == OrchestrationRoadmapNodeKind.Task)
            {
                var block = PlaceTask(child, cursorX, flowY);
                cursorX += block.Width + FlowGap;
                flowBottom = Math.Max(flowBottom, block.Bottom);
                continue;
            }

            if (child.Kind != OrchestrationRoadmapNodeKind.ParallelSplit)
            {
                var size = Dimensions(child);
                nodes.Add(RenderNode(child, cursorX, flowY + ((CardHeight - size.Height) / 2m),
                    size.Width, size.Height));
                cursorX += size.Width + FlowGap;
                flowBottom = Math.Max(flowBottom, flowY + size.Height);
                continue;
            }

            var joinIndex = FindJoin(flowChildren, index + 1);
            var groupEnd = joinIndex >= 0 ? joinIndex : flowChildren.Length;
            var tasks = flowChildren.Skip(index + 1).Take(groupEnd - index - 1)
                .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Task)
                .ToArray();
            nodes.Add(RenderNode(child, cursorX, flowY + ((CardHeight - ConnectorHeight) / 2m),
                ConnectorWidth, ConnectorHeight));
            cursorX += ConnectorWidth + FlowGap;

            var laneX = cursorX;
            var laneWidth = 0m;
            var reservedPrefix = tasks.Length == 0 ? 0m : tasks.Max(ConditionPrefix);
            for (var lane = 0; lane < tasks.Length; lane++)
            {
                var laneY = flowY + (lane * (CardHeight + LaneGap));
                var block = PlaceTask(tasks[lane], laneX, laneY, reservedPrefix);
                laneWidth = Math.Max(laneWidth, block.Width);
                flowBottom = Math.Max(flowBottom, block.Bottom);
            }
            cursorX += laneWidth + FlowGap;

            if (joinIndex >= 0)
            {
                var join = flowChildren[joinIndex];
                nodes.Add(RenderNode(join, cursorX, flowY + ((CardHeight - ConnectorHeight) / 2m),
                    ConnectorWidth, ConnectorHeight));
                cursorX += ConnectorWidth + FlowGap;
                index = joinIndex;
            }
            else
            {
                index = groupEnd - 1;
            }
        }

        var looseConditions = conditionChildren.Where(condition => !placedConditions.Contains(condition.Id)).ToArray();
        if (looseConditions.Length > 0)
        {
            var looseY = flowBottom + 48m;
            var looseX = frameX + StagePadding;
            foreach (var condition in looseConditions)
            {
                nodes.Add(RenderNode(condition, looseX, looseY, ConditionWidth, ConditionHeight));
                looseX += ConditionWidth + FlowGap;
            }
        }

        var contentRight = Math.Max(stageNode.X + stageNode.Width, nodes.Max(node => node.X + node.Width));
        var contentBottom = Math.Max(stageNode.Y + stageNode.Height, nodes.Max(node => node.Y + node.Height));
        var width = Math.Max(720m, contentRight - frameX + StagePadding);
        var height = contentBottom - frameY + StagePadding;
        var order = Number(stage.Data.GetValueOrDefault("Order"));
        var label = order == int.MaxValue ? "Stage" : $"Stage {order}";
        return new StageLayout(new OrchestrationRoadmapRenderGroup(stage.Id, label, frameX, frameY, width, height), nodes);
    }

    private static void CenterStageEntrance(List<OrchestrationRoadmapRenderNode> nodes,
        string stageNodeId, decimal frameX, decimal frameWidth, IReadOnlyDictionary<string, int> nodeOrder)
    {
        var stageIndex = nodes.FindIndex(node => string.Equals(node.Node.Id, stageNodeId, StringComparison.OrdinalIgnoreCase));
        if (stageIndex < 0) return;
        var stage = nodes[stageIndex];
        nodes[stageIndex] = stage with { X = frameX + ((frameWidth - stage.Width) / 2m) };

        var conditions = nodes
            .Select((node, index) => (Node: node, Index: index))
            .Where(item => item.Node.Node.Kind == OrchestrationRoadmapNodeKind.Condition && Targets(item.Node.Node, stageNodeId))
            .OrderBy(item => ConditionRank(item.Node.Node))
            .ThenBy(item => nodeOrder[item.Node.Node.Id])
            .ToArray();
        if (conditions.Length == 0) return;
        var rowWidth = (conditions.Length * ConditionWidth) + ((conditions.Length - 1) * ConditionGap);
        var x = frameX + ((frameWidth - rowWidth) / 2m);
        foreach (var condition in conditions)
        {
            nodes[condition.Index] = condition.Node with { X = x };
            x += ConditionWidth + ConditionGap;
        }
    }

    private static bool Targets(OrchestrationRoadmapNode condition, string targetNodeId)
        => string.Equals(condition.Data.GetValueOrDefault("Target node"), targetNodeId,
            StringComparison.OrdinalIgnoreCase);

    private static int ConditionRank(OrchestrationRoadmapNode condition)
        => string.Equals(condition.Data.GetValueOrDefault("Condition kind"), "Branch route",
            StringComparison.OrdinalIgnoreCase) ? 0 : 1;

    private static int FindJoin(IReadOnlyList<OrchestrationRoadmapNode> children, int start)
    {
        for (var index = start; index < children.Count; index++)
            if (children[index].Kind == OrchestrationRoadmapNodeKind.ParallelJoin) return index;
        return -1;
    }

    private static (decimal Width, decimal Height) Dimensions(OrchestrationRoadmapNode node) => node.Kind switch
    {
        OrchestrationRoadmapNodeKind.ParallelSplit or OrchestrationRoadmapNodeKind.ParallelJoin
            => (ConnectorWidth, ConnectorHeight),
        OrchestrationRoadmapNodeKind.Condition => (ConditionWidth, ConditionHeight),
        _ => (CardWidth, CardHeight)
    };

    private static OrchestrationRoadmapRenderNode RenderNode(OrchestrationRoadmapNode node,
        decimal x, decimal y, decimal width, decimal height)
        => new(node, x, y, width, height, CssKind(node.Kind), Eyebrow(node), Meta(node));

    private static IReadOnlyList<OrchestrationRoadmapRenderEdge> RenderEdges(
        IReadOnlyList<OrchestrationRoadmapEdge> edges,
        IReadOnlyDictionary<string, OrchestrationRoadmapRenderNode> nodes)
    {
        var routes = edges
            .Where(edge => nodes.ContainsKey(edge.FromNodeId) && nodes.ContainsKey(edge.ToNodeId))
            .Select(edge => new EdgeRoute(edge, nodes[edge.FromNodeId], nodes[edge.ToNodeId],
                Orientation(nodes[edge.FromNodeId], nodes[edge.ToNodeId])))
            .ToArray();
        var sourceOffsets = PortOffsets(routes, true);
        var targetOffsets = PortOffsets(routes, false);

        return routes.Select(route => RenderEdge(route.Edge, route.Source, route.Target, route.Orientation,
            sourceOffsets.GetValueOrDefault(route.Edge.Id), targetOffsets.GetValueOrDefault(route.Edge.Id))).ToArray();
    }

    private static IReadOnlyDictionary<string, decimal> PortOffsets(IReadOnlyList<EdgeRoute> routes, bool source)
    {
        var offsets = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var groups = routes.GroupBy(route =>
            (NodeId: source ? route.Edge.FromNodeId : route.Edge.ToNodeId, route.Orientation));
        foreach (var group in groups)
        {
            var ordered = group.OrderBy(route => PerpendicularCenter(source ? route.Target : route.Source,
                    route.Orientation))
                .ThenBy(route => route.Edge.Id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var endpoint = source ? ordered[0].Source : ordered[0].Target;
            var dimension = group.Key.Orientation == EdgeOrientation.Horizontal ? endpoint.Height : endpoint.Width;
            var maximumSpan = group.Key.Orientation == EdgeOrientation.Horizontal ? 28m : 96m;
            var span = Math.Min(maximumSpan, dimension * .55m);
            for (var index = 0; index < ordered.Length; index++)
                offsets[ordered[index].Edge.Id] = PortOffset(index, ordered.Length, span);
        }

        return offsets;
    }

    private static decimal PortOffset(int index, int count, decimal span)
        => count <= 1 ? 0m : (-span / 2m) + (index * (span / (count - 1m)));

    private static decimal PerpendicularCenter(OrchestrationRoadmapRenderNode node, EdgeOrientation orientation)
        => orientation == EdgeOrientation.Horizontal
            ? node.Y + (node.Height / 2m)
            : node.X + (node.Width / 2m);

    private static EdgeOrientation Orientation(OrchestrationRoadmapRenderNode source,
        OrchestrationRoadmapRenderNode target)
    {
        var targetIsBelow = target.Y >= source.Y + source.Height + 10m;
        var sameStage = !string.IsNullOrWhiteSpace(source.Node.ParentNodeId)
            && string.Equals(source.Node.ParentNodeId, target.Node.ParentNodeId, StringComparison.OrdinalIgnoreCase);
        var internalLeftToRightFlow = sameStage
            && target.X >= source.X + source.Width + 10m
            && source.Node.Kind != OrchestrationRoadmapNodeKind.Stage
            && target.Node.Kind != OrchestrationRoadmapNodeKind.Stage;

        if (targetIsBelow && !internalLeftToRightFlow) return EdgeOrientation.Downstream;
        if (target.X >= source.X + source.Width + 10m) return EdgeOrientation.Horizontal;
        if (targetIsBelow) return EdgeOrientation.Downstream;
        return EdgeOrientation.Return;
    }

    private static OrchestrationRoadmapRenderEdge RenderEdge(OrchestrationRoadmapEdge edge,
        OrchestrationRoadmapRenderNode source, OrchestrationRoadmapRenderNode target,
        EdgeOrientation orientation, decimal sourceOffset, decimal targetOffset)
    {
        var sourceCenterX = source.X + (source.Width / 2m);
        var sourceCenterY = source.Y + (source.Height / 2m);
        var targetCenterX = target.X + (target.Width / 2m);
        var targetCenterY = target.Y + (target.Height / 2m);

        if (orientation == EdgeOrientation.Horizontal)
        {
            var startX = source.X + source.Width;
            var endX = target.X;
            var startY = sourceCenterY + sourceOffset;
            var endY = targetCenterY + targetOffset;
            var curveEndX = endX - 14m;
            var handle = Math.Clamp((curveEndX - startX) * .42m, 24m, 132m);
            return new OrchestrationRoadmapRenderEdge(edge,
                $"M {N(startX)} {N(startY)} C {N(startX + handle)} {N(startY)} {N(curveEndX - handle)} {N(endY)} {N(curveEndX)} {N(endY)} L {N(endX)} {N(endY)}",
                ArrowRight(endX, endY),
                (startX + endX) / 2m, ((startY + endY) / 2m) - 10m);
        }

        if (orientation == EdgeOrientation.Downstream)
        {
            var startY = source.Y + source.Height;
            var endY = target.Y;
            var startX = sourceCenterX + sourceOffset;
            var endX = targetCenterX + targetOffset;
            var curveEndY = endY - 14m;
            var handle = Math.Clamp((curveEndY - startY) * .42m, 28m, 150m);
            var downstream = $"M {N(startX)} {N(startY)} C {N(startX)} {N(startY + handle)} {N(endX)} {N(curveEndY - handle)} {N(endX)} {N(curveEndY)} L {N(endX)} {N(endY)}";
            return new OrchestrationRoadmapRenderEdge(edge, downstream,
                ArrowDown(endX, endY),
                (startX + endX) / 2m, ((startY + endY) / 2m) - 10m);
        }

        var returnStartX = sourceCenterX + sourceOffset;
        var returnEndX = targetCenterX + targetOffset;
        var startTopY = source.Y;
        var targetTopY = target.Y;
        var returnCurveEndY = targetTopY - 14m;
        var routeY = Math.Max(18m, Math.Min(startTopY, targetTopY) - 64m);
        var reverse = $"M {N(returnStartX)} {N(startTopY)} C {N(returnStartX)} {N(routeY)} {N(returnEndX)} {N(routeY)} {N(returnEndX)} {N(returnCurveEndY)} L {N(returnEndX)} {N(targetTopY)}";
        return new OrchestrationRoadmapRenderEdge(edge, reverse,
            ArrowDown(returnEndX, targetTopY),
            (returnStartX + returnEndX) / 2m, routeY - 10m);
    }

    private static string ArrowRight(decimal tipX, decimal tipY)
        => $"M {N(tipX)} {N(tipY)} L {N(tipX - 11m)} {N(tipY - 6m)} L {N(tipX - 11m)} {N(tipY + 6m)} Z";

    private static string ArrowDown(decimal tipX, decimal tipY)
        => $"M {N(tipX)} {N(tipY)} L {N(tipX - 6m)} {N(tipY - 11m)} L {N(tipX + 6m)} {N(tipY - 11m)} Z";

    private static int Number(string? value) => int.TryParse(value, out var result) ? result : int.MaxValue;

    private static string CssKind(OrchestrationRoadmapNodeKind kind) => kind switch
    {
        OrchestrationRoadmapNodeKind.Trigger => "trigger",
        OrchestrationRoadmapNodeKind.Stage => "stage",
        OrchestrationRoadmapNodeKind.Task => "task",
        OrchestrationRoadmapNodeKind.Condition => "condition",
        OrchestrationRoadmapNodeKind.ParallelSplit => "parallel split",
        OrchestrationRoadmapNodeKind.ParallelJoin => "parallel join",
        _ => "node"
    };

    private static string Eyebrow(OrchestrationRoadmapNode node) => node.Kind switch
    {
        OrchestrationRoadmapNodeKind.ParallelSplit => "Fork",
        OrchestrationRoadmapNodeKind.ParallelJoin => "Join",
        OrchestrationRoadmapNodeKind.Condition => "Condition",
        _ => node.Data.GetValueOrDefault("Element") ?? node.Kind.ToString()
    };

    private static string? Meta(OrchestrationRoadmapNode node)
    {
        if (node.Kind == OrchestrationRoadmapNodeKind.Stage)
            return CountMeta(node.Data.GetValueOrDefault("Tasks"), "task", "tasks");
        if (node.Kind is OrchestrationRoadmapNodeKind.ParallelSplit or OrchestrationRoadmapNodeKind.ParallelJoin)
            return CountMeta(node.Data.GetValueOrDefault("Tasks"), "lane", "lanes");
        if (node.Kind == OrchestrationRoadmapNodeKind.Condition)
            return node.Data.GetValueOrDefault("Expression") ?? node.Data.GetValueOrDefault("Engine");
        if (node.Kind == OrchestrationRoadmapNodeKind.Task)
            return node.Data.GetValueOrDefault("Kind") ?? node.Data.GetValueOrDefault("Execution");
        return node.Data.GetValueOrDefault("Type") ?? node.Data.GetValueOrDefault("Channel");
    }

    private static string? CountMeta(string? value, string singular, string plural)
        => int.TryParse(value, out var count) ? $"{count} {(count == 1 ? singular : plural)}" : null;

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record StageLayout(OrchestrationRoadmapRenderGroup Group,
        IReadOnlyList<OrchestrationRoadmapRenderNode> Nodes);

    private sealed record TaskBlock(decimal Width, decimal Bottom);

    private sealed record EdgeRoute(OrchestrationRoadmapEdge Edge,
        OrchestrationRoadmapRenderNode Source,
        OrchestrationRoadmapRenderNode Target,
        EdgeOrientation Orientation);

    private enum EdgeOrientation
    {
        Horizontal,
        Downstream,
        Return
    }
}
