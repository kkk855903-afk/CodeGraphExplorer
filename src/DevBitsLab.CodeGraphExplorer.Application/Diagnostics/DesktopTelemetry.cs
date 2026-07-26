using System.Diagnostics.Metrics;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Diagnostics;

public static class DesktopTelemetry
{
    private static readonly Meter Meter =
        new("DevBitsLab.CodeGraphExplorer", "1.0");
    private static readonly Counter<long> PathQueryCounter =
        Meter.CreateCounter<long>("desktop.path.queries");
    private static readonly Counter<long> McpCallCounter =
        Meter.CreateCounter<long>("desktop.mcp.calls");
    private static readonly Counter<long> McpFailureCounter =
        Meter.CreateCounter<long>("desktop.mcp.failures");
    private static readonly Counter<long> TruncationCounter =
        Meter.CreateCounter<long>("desktop.path.truncated");
    private static readonly Counter<long> BreakpointCounter =
        Meter.CreateCounter<long>("desktop.path.breakpoints");
    private static readonly Histogram<double> McpDuration =
        Meter.CreateHistogram<double>("desktop.mcp.duration", "ms");
    private static readonly Histogram<double> PathDuration =
        Meter.CreateHistogram<double>("desktop.path.duration", "ms");

    private static long _pathQueries;
    private static long _mcpCalls;
    private static long _mcpFailures;
    private static long _lastMcpDurationBits;
    private static long _lastPathDurationBits;
    private static long _lastFirstPathBits;
    private static long _lastNodeCount;
    private static long _lastEdgeCount;
    private static long _truncatedQueries;
    private static long _breakpoints;

    public static void RecordMcp(double milliseconds, bool failed)
    {
        Interlocked.Increment(ref _mcpCalls);
        McpCallCounter.Add(1);
        McpDuration.Record(milliseconds);
        Interlocked.Exchange(
            ref _lastMcpDurationBits,
            BitConverter.DoubleToInt64Bits(milliseconds));
        if (failed)
        {
            Interlocked.Increment(ref _mcpFailures);
            McpFailureCounter.Add(1);
        }
    }

    public static void RecordPath(
        double milliseconds,
        PathResultDto result)
    {
        Interlocked.Increment(ref _pathQueries);
        PathQueryCounter.Add(1);
        PathDuration.Record(milliseconds);
        Interlocked.Exchange(
            ref _lastPathDurationBits,
            BitConverter.DoubleToInt64Bits(milliseconds));
        Interlocked.Exchange(
            ref _lastFirstPathBits,
            BitConverter.DoubleToInt64Bits(milliseconds));
        var nodes = result.Paths.Sum(path =>
            path.Steps.Count
            + path.Steps.Sum(step => step.CollapsedNodeCount));
        var edges = result.Paths.Sum(path =>
            path.Steps.Count(step => step.IncomingEdge is not null)
            + path.Steps.Sum(step => step.CollapsedSteps.Count));
        Interlocked.Exchange(ref _lastNodeCount, nodes);
        Interlocked.Exchange(ref _lastEdgeCount, edges);
        if (result.Completeness.Truncated)
        {
            Interlocked.Increment(ref _truncatedQueries);
            TruncationCounter.Add(1);
        }
        var breakpoints = result.Paths.Count(path =>
            path.Breakpoint is not null);
        if (breakpoints > 0)
        {
            Interlocked.Add(ref _breakpoints, breakpoints);
            BreakpointCounter.Add(breakpoints);
        }
    }

    public static DesktopMetricsDto Snapshot() =>
        new(
            Interlocked.Read(ref _pathQueries),
            Interlocked.Read(ref _mcpCalls),
            Interlocked.Read(ref _mcpFailures),
            ReadDouble(ref _lastMcpDurationBits),
            ReadDouble(ref _lastPathDurationBits),
            ReadDouble(ref _lastFirstPathBits),
            Interlocked.Read(ref _lastNodeCount),
            Interlocked.Read(ref _lastEdgeCount),
            CacheHits: 0,
            Interlocked.Read(ref _truncatedQueries),
            Interlocked.Read(ref _breakpoints));

    private static double ReadDouble(ref long bits) =>
        BitConverter.Int64BitsToDouble(Interlocked.Read(ref bits));
}
