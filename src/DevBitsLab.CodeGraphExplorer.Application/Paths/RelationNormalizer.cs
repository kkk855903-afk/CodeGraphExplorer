using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed record NormalizedRelation(
    string Relation,
    BoundaryKindDto Boundary,
    string Label);

public static class RelationNormalizer
{
    public static readonly IReadOnlyDictionary<string, NormalizedRelation>
        Relations =
            new Dictionary<string, NormalizedRelation>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["binds-path"] = new(
                    "binds-path",
                    BoundaryKindDto.None,
                    "UI binding"),
                ["command-executes"] = new(
                    "command-executes",
                    BoundaryKindDto.None,
                    "command execution"),
                ["calls"] = new(
                    "calls",
                    BoundaryKindDto.None,
                    "call"),
                ["grpc-calls"] = new(
                    "grpc-calls",
                    BoundaryKindDto.Grpc,
                    "gRPC client call"),
                ["rpc-dispatches-to"] = new(
                    "rpc-dispatches-to",
                    BoundaryKindDto.Grpc,
                    "gRPC server dispatch"),
                ["pinvoke-maps-to"] = new(
                    "pinvoke-maps-to",
                    BoundaryKindDto.PInvoke,
                    "P/Invoke mapping"),
                ["implements"] = new(
                    "implements",
                    BoundaryKindDto.Interface,
                    "interface implementation"),
                ["interface-dispatches-to"] = new(
                    "interface-dispatches-to",
                    BoundaryKindDto.Interface,
                    "interface dispatch"),
                ["handles-event"] = new(
                    "handles-event",
                    BoundaryKindDto.Event,
                    "event handler"),
                ["raises-event"] = new(
                    "raises-event",
                    BoundaryKindDto.Event,
                    "event dispatch"),
                ["schedules"] = new(
                    "schedules",
                    BoundaryKindDto.Async,
                    "async scheduling"),
                ["awaits"] = new(
                    "awaits",
                    BoundaryKindDto.Async,
                    "async continuation"),
                ["starts-process"] = new(
                    "starts-process",
                    BoundaryKindDto.Process,
                    "process boundary"),
                ["writes"] = new(
                    "writes",
                    BoundaryKindDto.StateChange,
                    "state change"),
                ["reads-file"] = new(
                    "reads-file",
                    BoundaryKindDto.InputOutput,
                    "file input"),
                ["writes-file"] = new(
                    "writes-file",
                    BoundaryKindDto.InputOutput,
                    "file output"),
                ["throws"] = new(
                    "throws",
                    BoundaryKindDto.Exception,
                    "exception flow"),
                ["catches"] = new(
                    "catches",
                    BoundaryKindDto.Exception,
                    "exception handler"),
            };

    public static readonly IReadOnlyDictionary<EvidenceConfidenceDto, double>
        ConfidenceWeights =
            new Dictionary<EvidenceConfidenceDto, double>
            {
                [EvidenceConfidenceDto.Exact] = 1,
                [EvidenceConfidenceDto.Semantic] = 0.85,
                [EvidenceConfidenceDto.Runtime] = 0.8,
                [EvidenceConfidenceDto.Inferred] = 0.55,
                [EvidenceConfidenceDto.Manual] = 0.5,
                [EvidenceConfidenceDto.Unknown] = 0.25,
            };

    public static readonly IReadOnlyDictionary<string, double>
        ProducerWeights =
            new Dictionary<string, double>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["roslyn"] = 1,
                ["roslyn-indexer"] = 1,
                ["xaml-indexer"] = 0.95,
                ["grpc-contract-linker"] = 0.98,
                ["native-interop"] = 0.98,
                ["clang-indexer"] = 0.95,
                ["manual"] = 0.5,
            };

    public static PathCandidateDto Normalize(PathCandidateDto candidate)
    {
        var steps = candidate.Steps.Select((step, index) =>
        {
            if (step.IncomingEdge is null)
            {
                var role = Role(step.Symbol, null, index);
                return step with
                {
                    Index = index,
                    Role = role.Label,
                    RoleKind = role.Kind,
                    Boundary = BoundaryKindDto.None,
                };
            }

            var edge = step.IncomingEdge;
            var normalized = Relations.TryGetValue(
                edge.Relation,
                out var relation)
                ? relation
                : new NormalizedRelation(
                    edge.Relation,
                    edge.Boundary,
                    edge.Relation);
            var boundary = HasCondition(edge)
                ? BoundaryKindDto.Conditional
                : normalized.Boundary != BoundaryKindDto.None
                    ? normalized.Boundary
                    : edge.Boundary;
            edge = edge with { Boundary = boundary };
            var nodeRole = Role(step.Symbol, edge, index);
            return step with
            {
                Index = index,
                IncomingEdge = edge,
                Role = nodeRole.Label,
                RoleKind = nodeRole.Kind,
                Boundary = boundary,
                Evidence = edge.Evidence,
            };
        }).ToArray();
        return candidate with { Steps = steps };
    }

    public static double Confidence(EvidenceConfidenceDto confidence) =>
        ConfidenceWeights[confidence];

    public static double Producer(string producer) =>
        ProducerWeights.TryGetValue(producer, out var weight)
            ? weight
            : 0.7;

    private static bool HasCondition(EdgeDto edge) =>
        edge.Evidence.Any(item =>
            !string.IsNullOrWhiteSpace(item.Condition));

    private static (PathNodeRoleDto Kind, string Label) Role(
        SymbolDto symbol,
        EdgeDto? edge,
        int index)
    {
        if (index == 0)
        {
            return (PathNodeRoleDto.Entry, "execution entry");
        }
        if (symbol.Language == "xaml")
        {
            return (PathNodeRoleDto.UserInterface, "user interface");
        }
        if (edge?.Relation == "command-executes")
        {
            return (PathNodeRoleDto.Command, "command handler");
        }
        if (symbol.Language == "proto")
        {
            return (PathNodeRoleDto.Contract, "gRPC contract");
        }
        if (edge?.Relation == "rpc-dispatches-to")
        {
            return (PathNodeRoleDto.Handler, "server handler");
        }
        if (edge?.Boundary == BoundaryKindDto.PInvoke)
        {
            return (PathNodeRoleDto.NativeExport, "native export");
        }
        if (symbol.Language is "c" or "cpp")
        {
            return (PathNodeRoleDto.Algorithm, "native algorithm");
        }
        if (symbol.FullyQualifiedName.Contains(
                "Service",
                StringComparison.OrdinalIgnoreCase))
        {
            return (PathNodeRoleDto.Service, "service");
        }
        return (PathNodeRoleDto.Application, "application code");
    }
}
