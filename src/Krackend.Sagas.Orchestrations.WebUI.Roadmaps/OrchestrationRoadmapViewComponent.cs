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
    private const decimal StageGap = 124m;
    private const decimal LaneGap = 52m;
    private const decimal ParallelLaneGap = 74m;
    private const decimal FlowGap = 120m;
    private const decimal ParallelFlowGap = 190m;
    private const decimal ConditionGap = 40m;
    private const decimal TriggerGap = 72m;
    private const decimal TriggerBandGap = 140m;
    private const decimal StageFlowGap = 98m;
    private const decimal EntryTop = 76m;
    private const decimal InsertionSize = 38m;
    private const decimal InsertionPathOffset = 40m;
    private const decimal TerminalInsertionReserve = (FlowGap / 2m) + (InsertionSize / 2m) + StagePadding;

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
                Interaction = options.Interaction,
                CanEdit = options.CanEdit,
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
        var reserveTriggerBand = options.Interaction == OrchestrationRoadmapInteraction.Design &&
            options.CanEdit &&
            !options.Id.EndsWith("-compensation", StringComparison.OrdinalIgnoreCase);
        if (document.Nodes.Count == 0)
        {
            var emptyCanvasHeight = reserveTriggerBand ? 520m : 320m;
            return new OrchestrationRoadmapViewModel(options, [], [], [], [], [], 864m, emptyCanvasHeight);
        }

        var nodeOrder = document.Nodes.Select((node, index) => (node.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.OrdinalIgnoreCase);
        var renderedNodes = new List<OrchestrationRoadmapRenderNode>(document.Nodes.Count);
        var groups = new List<OrchestrationRoadmapRenderGroup>();
        var parallelGroups = new List<OrchestrationRoadmapRenderParallelGroup>();
        var triggers = document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Trigger)
            .OrderBy(node => nodeOrder[node.Id])
            .ToArray();
        var stages = document.Nodes
            .Where(node => node.Kind == OrchestrationRoadmapNodeKind.Stage)
            .OrderBy(node => Number(node.Data.GetValueOrDefault("Order")))
            .ThenBy(node => nodeOrder[node.Id])
            .ToArray();

        var triggerGates = document.Nodes
            .Where(IsGate)
            .Where(node => triggers.Any(trigger => Targets(node, trigger.Id)))
            .GroupBy(node => node.Data.GetValueOrDefault("Target node")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(ConditionRank).ToArray(),
                StringComparer.OrdinalIgnoreCase);

        // The forward designer always owns a trigger band, even before the first trigger
        // exists. Reserve it in layout so the first stage can never overlap that section.
        var groupY = triggers.Length > 0 || reserveTriggerBand
            ? EntryTop + CardHeight + TriggerBandGap
            : CanvasPadding;
        foreach (var stage in stages)
        {
            var children = document.Nodes
                .Where(node => string.Equals(node.ParentNodeId, stage.Id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => nodeOrder[node.Id])
                .ToArray();
            var layout = LayoutStage(stage, children, CanvasPadding, groupY,
                options.Interaction == OrchestrationRoadmapInteraction.Design && options.CanEdit);
            renderedNodes.AddRange(layout.Nodes);
            parallelGroups.AddRange(layout.ParallelGroups);
            groups.Add(layout.Group);
            groupY += layout.Group.Height + StageGap;
        }

        decimal TriggerBlockWidth(OrchestrationRoadmapNode trigger)
            => CardWidth + (triggerGates.TryGetValue(trigger.Id, out var gates)
                ? gates.Length * (ConditionGap + ConditionWidth)
                : 0m);

        var triggerContentWidth = triggers.Length == 0
            ? 0m
            : triggers.Sum(TriggerBlockWidth) + ((triggers.Length - 1) * TriggerGap);
        var triggerInsertWidth = reserveTriggerBand
            ? CardWidth + (triggers.Length > 0 ? TriggerGap : 0m)
            : 0m;
        var triggerLayoutWidth = triggerContentWidth + triggerInsertWidth;
        var commonGroupWidth = Math.Max(720m, Math.Max(triggerLayoutWidth + (StagePadding * 2m),
            groups.Count == 0 ? 0m : groups.Max(group => group.Width)));

        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            groups[index] = group with { Width = commonGroupWidth };
            CenterStageEntrance(renderedNodes, group.StageNodeId, group.X, commonGroupWidth, nodeOrder);
        }

        if (triggers.Length > 0)
        {
            var triggerX = CanvasPadding + ((commonGroupWidth - triggerLayoutWidth) / 2m);
            for (var index = 0; index < triggers.Length; index++)
            {
                var trigger = triggers[index];
                renderedNodes.Add(RenderNode(trigger, triggerX, EntryTop, CardWidth, CardHeight));
                triggerX += CardWidth;
                if (triggerGates.TryGetValue(trigger.Id, out var gates))
                {
                    foreach (var gate in gates)
                    {
                        triggerX += ConditionGap;
                        renderedNodes.Add(RenderNode(gate, triggerX,
                            EntryTop + ((CardHeight - ConditionHeight) / 2m),
                            ConditionWidth, ConditionHeight));
                        triggerX += ConditionWidth;
                    }
                }
                triggerX += TriggerGap;
            }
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
        var edges = RenderEdges(document.Edges, nodeMap, parallelGroups);
        var insertions = BuildInsertions(stages, document.Nodes, nodeOrder, renderedNodes, edges);
        var canvasWidth = Math.Max(720m, Math.Max(commonGroupWidth + (CanvasPadding * 2m),
            renderedNodes.Max(node => node.X + node.Width) + CanvasPadding));
        var canvasHeight = Math.Max(360m, Math.Max(
            renderedNodes.Max(node => node.Y + node.Height),
            groups.Count == 0 ? 0m : groups.Max(group => group.Y + group.Height)) + CanvasPadding);
        if (reserveTriggerBand && groups.Count == 0)
            canvasHeight = Math.Max(canvasHeight, 520m);
        return new OrchestrationRoadmapViewModel(options, groups, parallelGroups, renderedNodes, edges, insertions, canvasWidth, canvasHeight);
    }

    private static IReadOnlyList<OrchestrationRoadmapRenderInsertion> BuildInsertions(
        IReadOnlyList<OrchestrationRoadmapNode> stages,
        IReadOnlyList<OrchestrationRoadmapNode> documentNodes,
        IReadOnlyDictionary<string, int> nodeOrder,
        IReadOnlyList<OrchestrationRoadmapRenderNode> renderedNodes,
        IReadOnlyList<OrchestrationRoadmapRenderEdge> renderedEdges)
    {
        var result = new List<OrchestrationRoadmapRenderInsertion>();
        var renderMap = renderedNodes.ToDictionary(node => node.Node.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var stage in stages)
        {
            var children = documentNodes
                .Where(node => string.Equals(node.ParentNodeId, stage.Id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => nodeOrder[node.Id])
                .ToArray();
            var gates = children.Where(IsGate).ToArray();
            var flow = children.Where(node => !IsGate(node)).ToArray();
            var blocks = new List<InsertionBlock>();

            for (var index = 0; index < flow.Length; index++)
            {
                var node = flow[index];
                if (node.Kind == OrchestrationRoadmapNodeKind.Task)
                {
                    blocks.Add(CreateInsertionBlock(
                        node.Title,
                        node.Id,
                        null,
                        [node.Id],
                        gates,
                        renderMap));
                    continue;
                }

                if (node.Kind != OrchestrationRoadmapNodeKind.ParallelSplit) continue;
                var joinIndex = FindJoin(flow, index + 1);
                var endIndex = joinIndex >= 0 ? joinIndex : flow.Length - 1;
                var members = flow.Skip(index).Take(endIndex - index + 1).Select(item => item.Id).ToArray();
                var groupId = node.Data.GetValueOrDefault("Group") ??
                    node.Id.Replace("parallel-split-", string.Empty, StringComparison.OrdinalIgnoreCase);
                var groupName = node.Data.GetValueOrDefault("Group name") ?? "Parallel group";
                blocks.Add(CreateInsertionBlock(groupName, null, groupId, members, gates, renderMap));
                index = endIndex;
            }

            if (blocks.Count == 0) continue;
            var first = blocks[0];
            var firstEdge = renderedEdges.FirstOrDefault(edge =>
                string.Equals(edge.Edge.FromNodeId, stage.Id, StringComparison.OrdinalIgnoreCase) &&
                first.MemberIds.Contains(edge.Edge.ToNodeId));
            // Anchor the first insertion to the rendered connector itself. Deriving it
            // from the target card with a fixed X/Y offset leaves the control floating
            // whenever the stage entrance approaches the first item on a diagonal.
            var firstCenter = firstEdge is null
                ? new OrchestrationRoadmapPoint(first.Left - (FlowGap / 2m), first.CenterY)
                : new OrchestrationRoadmapPoint(firstEdge.InsertionX, firstEdge.InsertionY);
            result.Add(CreateInsertion(stage.Id, null, first, firstCenter,
                $"Insert before {first.Label}", true, false));

            for (var index = 0; index < blocks.Count - 1; index++)
            {
                var previous = blocks[index];
                var next = blocks[index + 1];
                var connectingEdge = renderedEdges.FirstOrDefault(edge =>
                    !edge.Edge.IsBranch &&
                    previous.MemberIds.Contains(edge.Edge.FromNodeId) &&
                    next.MemberIds.Contains(edge.Edge.ToNodeId));
                var center = connectingEdge is null
                    ? new OrchestrationRoadmapPoint((previous.Right + next.Left) / 2m,
                        (previous.CenterY + next.CenterY) / 2m)
                    : new OrchestrationRoadmapPoint(connectingEdge.LabelX, connectingEdge.LabelY + 10m);
                result.Add(CreateInsertion(stage.Id, previous, next, center,
                    $"Insert between {previous.Label} and {next.Label}", false, false));
            }

            var last = blocks[^1];
            var lastCenter = new OrchestrationRoadmapPoint(last.Right + (FlowGap / 2m), last.CenterY);
            result.Add(CreateInsertion(stage.Id, last, null, lastCenter,
                $"Insert after {last.Label}", true, true));
        }

        return result;
    }

    private static InsertionBlock CreateInsertionBlock(
        string label,
        string? taskNodeId,
        string? groupId,
        IEnumerable<string> memberIds,
        IReadOnlyList<OrchestrationRoadmapNode> gates,
        IReadOnlyDictionary<string, OrchestrationRoadmapRenderNode> renderMap)
    {
        var members = memberIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gate in gates.Where(gate =>
                     members.Contains(gate.Data.GetValueOrDefault("Target node") ?? string.Empty)))
            members.Add(gate.Id);

        var renderedMembers = members.Where(renderMap.ContainsKey).Select(id => renderMap[id]).ToArray();
        var left = renderedMembers.Min(node => node.X);
        var right = renderedMembers.Max(node => node.X + node.Width);
        var task = taskNodeId is not null && renderMap.TryGetValue(taskNodeId, out var renderedTask)
            ? renderedTask
            : null;
        var centerY = task is not null
            ? task.Y + (task.Height / 2m)
            : (renderedMembers.Min(node => node.Y) + renderedMembers.Max(node => node.Y + node.Height)) / 2m;
        return new InsertionBlock(label, taskNodeId, groupId, members, left, right, centerY);
    }

    private static OrchestrationRoadmapRenderInsertion CreateInsertion(
        string stageNodeId,
        InsertionBlock? previous,
        InsertionBlock? next,
        OrchestrationRoadmapPoint center,
        string label,
        bool isEndpoint,
        bool isTerminal)
        => new(
            stageNodeId,
            previous?.TaskNodeId,
            next?.TaskNodeId,
            previous?.GroupId,
            next?.GroupId,
            center.X - (InsertionSize / 2m),
            center.Y - (InsertionSize / 2m),
            label,
            isEndpoint,
            isTerminal);

    private static StageLayout LayoutStage(OrchestrationRoadmapNode stage,
        IReadOnlyList<OrchestrationRoadmapNode> children, decimal frameX, decimal frameY,
        bool reserveTerminalInsertion)
    {
        var nodes = new List<OrchestrationRoadmapRenderNode>(children.Count + 1);
        var parallelGroups = new List<OrchestrationRoadmapRenderParallelGroup>();
        var gateChildren = children.Where(IsGate).ToArray();
        var stageConditions = gateChildren.Where(node => Targets(node, stage.Id))
            .OrderBy(ConditionRank)
            .ToArray();
        var gatesByTarget = gateChildren
            .Where(node => !string.IsNullOrWhiteSpace(node.Data.GetValueOrDefault("Target node")))
            .GroupBy(node => node.Data.GetValueOrDefault("Target node")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(ConditionRank).ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var placedGates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var entryY = frameY + StagePadding;
        var entranceX = frameX + StagePadding;
        foreach (var condition in stageConditions)
        {
            nodes.Add(RenderNode(condition, entranceX, entryY, ConditionWidth, ConditionHeight));
            placedGates.Add(condition.Id);
            entranceX += ConditionWidth + ConditionGap;
        }

        var stageY = entryY + (stageConditions.Length > 0 ? ConditionHeight + 42m : 0m);
        var stageNode = RenderNode(stage, frameX + StagePadding, stageY, CardWidth, CardHeight);
        nodes.Add(stageNode);

        var flowChildren = children.Where(node => !IsGate(node)).ToArray();
        var maximumLaneCount = 1;
        for (var childIndex = 0; childIndex < flowChildren.Length; childIndex++)
        {
            if (flowChildren[childIndex].Kind != OrchestrationRoadmapNodeKind.ParallelSplit) continue;
            var matchingJoin = FindJoin(flowChildren, childIndex + 1);
            var parallelEnd = matchingJoin >= 0 ? matchingJoin : flowChildren.Length;
            maximumLaneCount = Math.Max(maximumLaneCount, flowChildren
                .Skip(childIndex + 1)
                .Take(parallelEnd - childIndex - 1)
                .Count(node => node.Kind == OrchestrationRoadmapNodeKind.Task));
            childIndex = matchingJoin >= 0 ? matchingJoin : parallelEnd - 1;
        }

        var maximumLaneHeight = (maximumLaneCount * CardHeight) +
            (Math.Max(0, maximumLaneCount - 1) * ParallelLaneGap);
        var flowTop = stageNode.Y + CardHeight + StageFlowGap;
        var flowCenterY = flowTop + (maximumLaneHeight / 2m);
        var flowY = flowCenterY - (CardHeight / 2m);
        var cursorX = frameX + StagePadding;
        var flowBottom = flowY + CardHeight;

        decimal GatePrefix(OrchestrationRoadmapNode task)
            => gatesByTarget.TryGetValue(task.Id, out var gates)
                ? gates.Count(IsBeforeGate) * (ConditionWidth + ConditionGap)
                : 0m;

        decimal GateSuffix(OrchestrationRoadmapNode task)
            => gatesByTarget.TryGetValue(task.Id, out var gates)
                ? gates.Count(gate => !IsBeforeGate(gate)) * (ConditionWidth + ConditionGap)
                : 0m;

        TaskBlock PlaceTask(OrchestrationRoadmapNode task, decimal startX, decimal taskY,
            decimal? reservedPrefix = null)
        {
            var prefix = GatePrefix(task);
            var taskOffset = Math.Max(prefix, reservedPrefix ?? prefix);
            var blockX = startX + taskOffset - prefix;
            if (gatesByTarget.TryGetValue(task.Id, out var taskGates))
            {
                foreach (var gate in taskGates.Where(IsBeforeGate))
                {
                    nodes.Add(RenderNode(gate, blockX, taskY + ((CardHeight - ConditionHeight) / 2m),
                        ConditionWidth, ConditionHeight));
                    placedGates.Add(gate.Id);
                    blockX += ConditionWidth + ConditionGap;
                }
            }

            nodes.Add(RenderNode(task, blockX, taskY, CardWidth, CardHeight));
            blockX += CardWidth + ConditionGap;
            if (gatesByTarget.TryGetValue(task.Id, out taskGates))
            {
                foreach (var gate in taskGates.Where(gate => !IsBeforeGate(gate)))
                {
                    nodes.Add(RenderNode(gate, blockX, taskY + ((CardHeight - ConditionHeight) / 2m),
                        ConditionWidth, ConditionHeight));
                    placedGates.Add(gate.Id);
                    blockX += ConditionWidth + ConditionGap;
                }
            }

            return new TaskBlock(taskOffset + CardWidth + GateSuffix(task), taskY + CardHeight);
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
            var laneContentHeight = (Math.Max(1, tasks.Length) * CardHeight) +
                (Math.Max(0, tasks.Length - 1) * ParallelLaneGap);
            var laneTop = flowCenterY - (laneContentHeight / 2m);
            var connectorY = flowCenterY - (ConnectorHeight / 2m);
            nodes.Add(RenderNode(child, cursorX, connectorY,
                ConnectorWidth, ConnectorHeight));
            cursorX += ConnectorWidth + ParallelFlowGap;

            var laneX = cursorX;
            var laneWidth = tasks.Length == 0 ? CardWidth : 0m;
            var reservedPrefix = tasks.Length == 0 ? 0m : tasks.Max(GatePrefix);
            for (var lane = 0; lane < tasks.Length; lane++)
            {
                var laneY = laneTop + (lane * (CardHeight + ParallelLaneGap));
                var block = PlaceTask(tasks[lane], laneX, laneY, reservedPrefix);
                laneWidth = Math.Max(laneWidth, block.Width);
                flowBottom = Math.Max(flowBottom, block.Bottom);
            }
            var groupId = child.Data.GetValueOrDefault("Group") ??
                child.Id.Replace("parallel-split-", string.Empty, StringComparison.OrdinalIgnoreCase);
            var groupName = child.Data.GetValueOrDefault("Group name") ?? "Parallel group";
            // Keep a dedicated footer below the lanes. The add-task affordance belongs to
            // the group, but must never overlay its last task.
            var groupHeight = laneContentHeight + 82m;
            parallelGroups.Add(new OrchestrationRoadmapRenderParallelGroup(
                groupId,
                stage.Id,
                groupName,
                laneX - 24m,
                laneTop - 30m,
                laneWidth + 48m,
                groupHeight,
                tasks.Length));
            flowBottom = Math.Max(flowBottom, laneTop - 30m + groupHeight);
            cursorX += laneWidth + ParallelFlowGap;

            if (joinIndex >= 0)
            {
                var join = flowChildren[joinIndex];
                nodes.Add(RenderNode(join, cursorX, connectorY,
                    ConnectorWidth, ConnectorHeight));
                cursorX += ConnectorWidth + FlowGap;
                index = joinIndex;
            }
            else
            {
                index = groupEnd - 1;
            }
        }

        var looseGates = gateChildren.Where(gate => !placedGates.Contains(gate.Id)).ToArray();
        if (looseGates.Length > 0)
        {
            var looseY = flowBottom + 48m;
            var looseX = frameX + StagePadding;
            foreach (var gate in looseGates)
            {
                nodes.Add(RenderNode(gate, looseX, looseY, ConditionWidth, ConditionHeight));
                looseX += ConditionWidth + FlowGap;
            }
        }

        var contentRight = Math.Max(stageNode.X + stageNode.Width, nodes.Max(node => node.X + node.Width));
        // An empty stage still needs a real flow row. The designer renders its first-item
        // insertion slot there; reserving the row in layout keeps the control inside the
        // stage frame instead of overlaying the stage card.
        var emptyFlowBottom = flowChildren.Length == 0 ? flowY + CardHeight : 0m;
        var contentBottom = Math.Max(flowBottom,
            Math.Max(emptyFlowBottom,
                Math.Max(stageNode.Y + stageNode.Height, nodes.Max(node => node.Y + node.Height))));
        // The terminal flow insertion is centered half a flow gap after the last block.
        // Keep the entire circular control plus normal stage padding inside the frame.
        var rightPadding = reserveTerminalInsertion && flowChildren.Length > 0
            ? TerminalInsertionReserve
            : StagePadding;
        var width = Math.Max(720m, contentRight - frameX + rightPadding);
        var height = contentBottom - frameY + StagePadding;
        var order = Number(stage.Data.GetValueOrDefault("Order"));
        var label = order == int.MaxValue ? "Stage" : $"Stage {order}";
        return new StageLayout(new OrchestrationRoadmapRenderGroup(stage.Id, label, frameX, frameY, width, height), nodes, parallelGroups);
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
            .Where(item => IsGate(item.Node.Node) && Targets(item.Node.Node, stageNodeId))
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

    private static bool IsGate(OrchestrationRoadmapNode node)
        => node.Kind is OrchestrationRoadmapNodeKind.Condition
            or OrchestrationRoadmapNodeKind.Transformation
            or OrchestrationRoadmapNodeKind.Validation;

    private static bool IsBeforeGate(OrchestrationRoadmapNode node)
        => !string.Equals(node.Data.GetValueOrDefault("Gate position"), "After", StringComparison.OrdinalIgnoreCase);

    private static int ConditionRank(OrchestrationRoadmapNode condition)
        => condition.Kind switch
        {
            OrchestrationRoadmapNodeKind.Condition when string.Equals(
                condition.Data.GetValueOrDefault("Condition kind"), "Branch route",
                StringComparison.OrdinalIgnoreCase) => 0,
            OrchestrationRoadmapNodeKind.Condition => 10,
            OrchestrationRoadmapNodeKind.Transformation => 20,
            OrchestrationRoadmapNodeKind.Validation when IsBeforeGate(condition) => 30,
            OrchestrationRoadmapNodeKind.Validation => 40,
            _ => 50
        };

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
        OrchestrationRoadmapNodeKind.Condition or OrchestrationRoadmapNodeKind.Transformation
            or OrchestrationRoadmapNodeKind.Validation => (ConditionWidth, ConditionHeight),
        _ => (CardWidth, CardHeight)
    };

    private static OrchestrationRoadmapRenderNode RenderNode(OrchestrationRoadmapNode node,
        decimal x, decimal y, decimal width, decimal height)
        => new(node, x, y, width, height, CssKind(node.Kind), Eyebrow(node), Meta(node));

    private static IReadOnlyList<OrchestrationRoadmapRenderEdge> RenderEdges(
        IReadOnlyList<OrchestrationRoadmapEdge> edges,
        IReadOnlyDictionary<string, OrchestrationRoadmapRenderNode> nodes,
        IReadOnlyList<OrchestrationRoadmapRenderParallelGroup> parallelGroups)
    {
        var routes = edges
            .GroupBy(edge => $"{edge.FromNodeId}\u001f{edge.ToNodeId}\u001f{edge.Label}\u001f{edge.IsBranch}",
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Where(edge => nodes.ContainsKey(edge.FromNodeId) && nodes.ContainsKey(edge.ToNodeId))
            .Select(edge => new EdgeRoute(edge, nodes[edge.FromNodeId], nodes[edge.ToNodeId],
                Orientation(nodes[edge.FromNodeId], nodes[edge.ToNodeId])))
            .ToArray();
        var sourceOffsets = PortOffsets(routes, true);
        var targetOffsets = PortOffsets(routes, false);

        return routes.Select(route => RenderEdge(route.Edge, route.Source, route.Target, route.Orientation,
            sourceOffsets.GetValueOrDefault(route.Edge.Id), targetOffsets.GetValueOrDefault(route.Edge.Id),
            parallelGroups)).ToArray();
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
            var isParallelConnector = group.Key.Orientation == EdgeOrientation.Horizontal &&
                                      endpoint.Node.Kind is OrchestrationRoadmapNodeKind.ParallelSplit or
                                          OrchestrationRoadmapNodeKind.ParallelJoin;
            var maximumSpan = group.Key.Orientation == EdgeOrientation.Horizontal
                ? isParallelConnector ? 44m : 28m
                : 96m;
            var span = Math.Min(maximumSpan, dimension * (isParallelConnector ? .84m : .55m));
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
        EdgeOrientation orientation, decimal sourceOffset, decimal targetOffset,
        IReadOnlyList<OrchestrationRoadmapRenderParallelGroup> parallelGroups)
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
            var insertion = PointBeforeCubicEnd(
                new OrchestrationRoadmapPoint(startX, startY),
                new OrchestrationRoadmapPoint(startX + handle, startY),
                new OrchestrationRoadmapPoint(curveEndX - handle, endY),
                new OrchestrationRoadmapPoint(curveEndX, endY),
                InsertionPathOffset);
            return new OrchestrationRoadmapRenderEdge(edge,
                $"M {N(startX)} {N(startY)} C {N(startX + handle)} {N(startY)} {N(curveEndX - handle)} {N(endY)} {N(curveEndX)} {N(endY)} L {N(endX)} {N(endY)}",
                ArrowRight(endX, endY),
                (startX + endX) / 2m, ((startY + endY) / 2m) - 10m,
                insertion.X, insertion.Y);
        }

        if (orientation == EdgeOrientation.Downstream)
        {
            if (source.Node.Kind == OrchestrationRoadmapNodeKind.ParallelJoin &&
                !string.Equals(source.Node.ParentNodeId, target.Node.ParentNodeId,
                    StringComparison.OrdinalIgnoreCase))
                return RenderParallelStageExit(edge, source, target, sourceOffset, targetOffset,
                    parallelGroups);

            var startY = source.Y + source.Height;
            var endY = target.Y;
            var startX = sourceCenterX + sourceOffset;
            var endX = targetCenterX + targetOffset;
            var curveEndY = endY - 14m;
            if (source.Node.Kind == OrchestrationRoadmapNodeKind.Stage)
            {
                var corridorLeft = Math.Min(startX, endX);
                var corridorRight = Math.Max(startX, endX);
                var blockers = parallelGroups
                    .Where(group => string.Equals(group.StageNodeId, source.Node.Id,
                        StringComparison.OrdinalIgnoreCase))
                    .Where(group => group.X < corridorRight && group.X + group.Width > corridorLeft)
                    .Where(group => group.Y < endY && group.Y + group.Height > startY)
                    .ToArray();
                if (blockers.Length > 0 && Math.Abs(endX - startX) >= 96m)
                {
                    // Tall parallel lanes can rise into the diagonal stage entrance even
                    // when a normal task precedes the fork. Travel on a curved rail above
                    // every intersecting group, then descend beside the first flow block.
                    var entranceRouteY = Math.Min(startY + 44m, blockers.Min(group => group.Y) - 34m);
                    entranceRouteY = Math.Min(entranceRouteY, curveEndY - 44m);
                    var direction = endX > startX ? 1m : -1m;
                    var distance = Math.Abs(endX - startX);
                    var corner = Math.Min(52m, distance / 4m);
                    var middle = Math.Max(24m, (distance - (corner * 2m)) * .34m);
                    var firstRailX = startX + (direction * corner);
                    var lastRailX = endX - (direction * corner);
                    var entrance = $"M {N(startX)} {N(startY)} " +
                                   $"C {N(startX)} {N(startY + 20m)} {N(startX)} {N(entranceRouteY)} {N(firstRailX)} {N(entranceRouteY)} " +
                                   $"C {N(firstRailX + (direction * middle))} {N(entranceRouteY)} {N(lastRailX - (direction * middle))} {N(entranceRouteY)} {N(lastRailX)} {N(entranceRouteY)} " +
                                   $"C {N(endX)} {N(entranceRouteY)} {N(endX)} {N(curveEndY - 20m)} {N(endX)} {N(curveEndY)} " +
                                   $"L {N(endX)} {N(endY)}";
                    var insertion = PointBeforeCubicEnd(
                        new OrchestrationRoadmapPoint(lastRailX, entranceRouteY),
                        new OrchestrationRoadmapPoint(endX, entranceRouteY),
                        new OrchestrationRoadmapPoint(endX, curveEndY - 20m),
                        new OrchestrationRoadmapPoint(endX, curveEndY),
                        InsertionPathOffset);
                    return new OrchestrationRoadmapRenderEdge(edge, entrance,
                        ArrowDown(endX, endY),
                        (firstRailX + lastRailX) / 2m, entranceRouteY - 10m,
                        insertion.X, insertion.Y);
                }
            }

            var handle = Math.Clamp((curveEndY - startY) * .42m, 28m, 150m);
            var downstream = $"M {N(startX)} {N(startY)} C {N(startX)} {N(startY + handle)} {N(endX)} {N(curveEndY - handle)} {N(endX)} {N(curveEndY)} L {N(endX)} {N(endY)}";
            var downstreamInsertion = PointBeforeCubicEnd(
                new OrchestrationRoadmapPoint(startX, startY),
                new OrchestrationRoadmapPoint(startX, startY + handle),
                new OrchestrationRoadmapPoint(endX, curveEndY - handle),
                new OrchestrationRoadmapPoint(endX, curveEndY),
                InsertionPathOffset);
            return new OrchestrationRoadmapRenderEdge(edge, downstream,
                ArrowDown(endX, endY),
                (startX + endX) / 2m, ((startY + endY) / 2m) - 10m,
                downstreamInsertion.X, downstreamInsertion.Y);
        }

        var returnStartX = sourceCenterX + sourceOffset;
        var returnEndX = targetCenterX + targetOffset;
        var startTopY = source.Y;
        var targetTopY = target.Y;
        var returnCurveEndY = targetTopY - 14m;
        var routeY = Math.Max(18m, Math.Min(startTopY, targetTopY) - 64m);
        var reverse = $"M {N(returnStartX)} {N(startTopY)} C {N(returnStartX)} {N(routeY)} {N(returnEndX)} {N(routeY)} {N(returnEndX)} {N(returnCurveEndY)} L {N(returnEndX)} {N(targetTopY)}";
        var reverseInsertion = PointBeforeCubicEnd(
            new OrchestrationRoadmapPoint(returnStartX, startTopY),
            new OrchestrationRoadmapPoint(returnStartX, routeY),
            new OrchestrationRoadmapPoint(returnEndX, routeY),
            new OrchestrationRoadmapPoint(returnEndX, returnCurveEndY),
            InsertionPathOffset);
        return new OrchestrationRoadmapRenderEdge(edge, reverse,
            ArrowDown(returnEndX, targetTopY),
            (returnStartX + returnEndX) / 2m, routeY - 10m,
            reverseInsertion.X, reverseInsertion.Y);
    }

    private static OrchestrationRoadmapRenderEdge RenderParallelStageExit(
        OrchestrationRoadmapEdge edge,
        OrchestrationRoadmapRenderNode source,
        OrchestrationRoadmapRenderNode target,
        decimal sourceOffset,
        decimal targetOffset,
        IReadOnlyList<OrchestrationRoadmapRenderParallelGroup> parallelGroups)
    {
        // A join is the right-hand exit of its parallel block. Leaving from its bottom
        // makes the generic downstream curve bend back underneath the lanes before it
        // reaches the following stage. Exit laterally first, descend on a clear rail to
        // the right of the group, and only turn toward the next stage in the inter-stage
        // gap. This keeps both the connector and its insertion controls unobstructed.
        var startX = source.X + source.Width;
        var startY = source.Y + (source.Height / 2m) + sourceOffset;
        var endX = target.X + (target.Width / 2m) + targetOffset;
        var endY = target.Y;
        var curveEndY = endY - 14m;
        var groupId = source.Node.Data.GetValueOrDefault("Group") ??
            source.Node.Id.Replace("parallel-join-", string.Empty, StringComparison.OrdinalIgnoreCase);
        var group = parallelGroups.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, groupId, StringComparison.OrdinalIgnoreCase));
        var corridorX = Math.Max(startX + 48m,
            group is null ? startX + 48m : group.X + group.Width + 48m);
        var railY = Math.Max(startY + 72m, endY - 54m);
        railY = Math.Min(railY, curveEndY - 26m);
        var exitCorner = 24m;
        var approachCorner = 22m;
        var path = $"M {N(startX)} {N(startY)} " +
                   $"C {N(startX + exitCorner)} {N(startY)} {N(corridorX)} {N(startY)} {N(corridorX)} {N(startY + exitCorner)} " +
                   $"L {N(corridorX)} {N(railY - exitCorner)} " +
                   $"C {N(corridorX)} {N(railY - 10m)} {N(corridorX - 10m)} {N(railY)} {N(corridorX - exitCorner)} {N(railY)} " +
                   $"L {N(endX + approachCorner)} {N(railY)} " +
                   $"C {N(endX + 10m)} {N(railY)} {N(endX)} {N(curveEndY - 10m)} {N(endX)} {N(curveEndY)} " +
                   $"L {N(endX)} {N(endY)}";
        var insertion = PointBeforeCubicEnd(
            new OrchestrationRoadmapPoint(endX + approachCorner, railY),
            new OrchestrationRoadmapPoint(endX + 10m, railY),
            new OrchestrationRoadmapPoint(endX, curveEndY - 10m),
            new OrchestrationRoadmapPoint(endX, curveEndY),
            InsertionPathOffset);

        return new OrchestrationRoadmapRenderEdge(edge, path,
            ArrowDown(endX, endY),
            (corridorX + endX) / 2m, railY - 10m,
            insertion.X, insertion.Y);
    }

    private static OrchestrationRoadmapPoint PointBeforeCubicEnd(
        OrchestrationRoadmapPoint start,
        OrchestrationRoadmapPoint control1,
        OrchestrationRoadmapPoint control2,
        OrchestrationRoadmapPoint end,
        decimal distance)
    {
        const int samples = 64;
        var previous = end;
        var covered = 0m;
        for (var index = 1; index <= samples; index++)
        {
            var t = 1m - (index / (decimal)samples);
            var current = CubicPoint(start, control1, control2, end, t);
            var segment = Distance(previous, current);
            if (covered + segment >= distance && segment > 0m)
            {
                var ratio = (distance - covered) / segment;
                return new OrchestrationRoadmapPoint(
                    previous.X + ((current.X - previous.X) * ratio),
                    previous.Y + ((current.Y - previous.Y) * ratio));
            }

            covered += segment;
            previous = current;
        }

        return start;
    }

    private static OrchestrationRoadmapPoint CubicPoint(
        OrchestrationRoadmapPoint start,
        OrchestrationRoadmapPoint control1,
        OrchestrationRoadmapPoint control2,
        OrchestrationRoadmapPoint end,
        decimal t)
    {
        var inverse = 1m - t;
        var startWeight = inverse * inverse * inverse;
        var control1Weight = 3m * inverse * inverse * t;
        var control2Weight = 3m * inverse * t * t;
        var endWeight = t * t * t;
        return new OrchestrationRoadmapPoint(
            (start.X * startWeight) + (control1.X * control1Weight) +
            (control2.X * control2Weight) + (end.X * endWeight),
            (start.Y * startWeight) + (control1.Y * control1Weight) +
            (control2.Y * control2Weight) + (end.Y * endWeight));
    }

    private static decimal Distance(OrchestrationRoadmapPoint first, OrchestrationRoadmapPoint second)
    {
        var x = (double)(second.X - first.X);
        var y = (double)(second.Y - first.Y);
        return (decimal)Math.Sqrt((x * x) + (y * y));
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
        OrchestrationRoadmapNodeKind.Transformation => "transformation",
        OrchestrationRoadmapNodeKind.Validation => "validation",
        OrchestrationRoadmapNodeKind.ParallelSplit => "parallel split",
        OrchestrationRoadmapNodeKind.ParallelJoin => "parallel join",
        _ => "node"
    };

    private static string Eyebrow(OrchestrationRoadmapNode node) => node.Kind switch
    {
        OrchestrationRoadmapNodeKind.ParallelSplit => "Fork",
        OrchestrationRoadmapNodeKind.ParallelJoin => "Join",
        OrchestrationRoadmapNodeKind.Condition => "Condition",
        OrchestrationRoadmapNodeKind.Transformation => "Transformation",
        OrchestrationRoadmapNodeKind.Validation => "Validation",
        _ => node.Data.GetValueOrDefault("Element") ?? node.Kind.ToString()
    };

    private static string? Meta(OrchestrationRoadmapNode node)
    {
        if (node.Kind == OrchestrationRoadmapNodeKind.Stage)
            return CountMeta(node.Data.GetValueOrDefault("Tasks"), "task", "tasks");
        if (node.Kind is OrchestrationRoadmapNodeKind.ParallelSplit or OrchestrationRoadmapNodeKind.ParallelJoin)
            return CountMeta(node.Data.GetValueOrDefault("Tasks"), "lane", "lanes");
        if (node.Kind is OrchestrationRoadmapNodeKind.Condition
            or OrchestrationRoadmapNodeKind.Transformation
            or OrchestrationRoadmapNodeKind.Validation)
            return node.Data.GetValueOrDefault("Expression") ?? node.Data.GetValueOrDefault("Engine");
        if (node.Kind == OrchestrationRoadmapNodeKind.Task)
            return node.Data.GetValueOrDefault("Kind") ?? node.Data.GetValueOrDefault("Execution");
        return node.Data.GetValueOrDefault("Type") ?? node.Data.GetValueOrDefault("Channel");
    }

    private static string? CountMeta(string? value, string singular, string plural)
        => int.TryParse(value, out var count) ? $"{count} {(count == 1 ? singular : plural)}" : null;

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record StageLayout(OrchestrationRoadmapRenderGroup Group,
        IReadOnlyList<OrchestrationRoadmapRenderNode> Nodes,
        IReadOnlyList<OrchestrationRoadmapRenderParallelGroup> ParallelGroups);

    private sealed record TaskBlock(decimal Width, decimal Bottom);

    private sealed record InsertionBlock(
        string Label,
        string? TaskNodeId,
        string? GroupId,
        IReadOnlySet<string> MemberIds,
        decimal Left,
        decimal Right,
        decimal CenterY);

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
