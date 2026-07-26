using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Api;

internal sealed class PathQuerySessionStore(
    IExecutionPathService service) : IHostedService
{
    private const int MaximumActiveSessions = 16;
    private const int MaximumRetainedSessions = 64;
    private const int MaximumRetainedEvents = 256;
    private readonly ConcurrentDictionary<string, Session> _sessions = [];
    private readonly CancellationTokenSource _stopping = new();
    private readonly object _stopGate = new();
    private Task? _stopTask;

    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public PathSessionDto Start(PathQueryDto query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_sessions.Values.Count(session => !session.IsCompleted)
            >= MaximumActiveSessions)
        {
            throw new InvalidOperationException(
                "The maximum number of active path sessions has been reached.");
        }

        TrimCompletedSessions();
        var queryId = Guid.NewGuid().ToString("N");
        var session = new Session(queryId, query, _stopping.Token);
        if (!_sessions.TryAdd(queryId, session))
        {
            throw new InvalidOperationException(
                "Could not allocate a path query session.");
        }
        session.Worker = RunAsync(session);
        return new PathSessionDto(
            queryId,
            $"{ApiVersions.RoutePrefix}/paths/{queryId}/events",
            session.StartedAt);
    }

    public async IAsyncEnumerable<PathProgressEventDto> ReadAsync(
        string queryId,
        long afterSequence,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(queryId, out var session))
        {
            throw new KeyNotFoundException(queryId);
        }

        while (true)
        {
            PathProgressEventDto[] available;
            Task changed;
            bool completed;
            lock (session.Gate)
            {
                available = session.Events
                    .Where(item => item.Sequence > afterSequence)
                    .ToArray();
                changed = session.Changed.Task;
                completed = session.IsCompleted;
            }

            foreach (var item in available)
            {
                afterSequence = item.Sequence;
                yield return item;
            }
            if (completed)
            {
                yield break;
            }
            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public bool Cancel(string queryId)
    {
        if (!_sessions.TryGetValue(queryId, out var session))
        {
            return false;
        }
        session.Cancellation.Cancel();
        return true;
    }

    public bool Contains(string queryId) => _sessions.ContainsKey(queryId);

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Task stopTask;
        lock (_stopGate)
        {
            stopTask = _stopTask ??= StopCoreAsync();
        }
        return stopTask.WaitAsync(cancellationToken);
    }

    private async Task StopCoreAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        var workers = _sessions.Values
            .Select(session => session.Worker)
            .Where(worker => worker is not null)
            .Cast<Task>()
            .ToArray();
        if (workers.Length > 0)
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        _stopping.Dispose();
    }

    private async Task RunAsync(Session session)
    {
        try
        {
            await foreach (var item in service.QueryProgressAsync(
                session.Query,
                session.Cancellation.Token).ConfigureAwait(false))
            {
                Append(session, item with { QueryId = session.QueryId });
            }
        }
        catch (OperationCanceledException)
        {
            AppendTerminal(
                session,
                PathProgressKindDto.Cancelled,
                "Path query cancelled.");
        }
        catch (Exception exception)
        {
            AppendTerminal(
                session,
                PathProgressKindDto.Failed,
                $"Path query failed: {exception.GetType().Name}.");
        }
        finally
        {
            Complete(session);
        }
    }

    private static void Append(
        Session session,
        PathProgressEventDto item)
    {
        TaskCompletionSource changed;
        lock (session.Gate)
        {
            session.Events.Add(item);
            if (session.Events.Count > MaximumRetainedEvents)
            {
                session.Events.RemoveAt(0);
            }
            changed = session.Changed;
            session.Changed = NewSignal();
        }
        changed.TrySetResult();
    }

    private static void AppendTerminal(
        Session session,
        PathProgressKindDto kind,
        string message)
    {
        long sequence;
        lock (session.Gate)
        {
            sequence = session.Events.Count == 0
                ? 1
                : session.Events[^1].Sequence + 1;
        }
        Append(
            session,
            new PathProgressEventDto(
                sequence,
                session.QueryId,
                kind,
                DateTimeOffset.UtcNow,
                message,
                0,
                0,
                null,
                null));
    }

    private static void Complete(Session session)
    {
        TaskCompletionSource changed;
        lock (session.Gate)
        {
            session.IsCompleted = true;
            changed = session.Changed;
            session.Changed = NewSignal();
        }
        changed.TrySetResult();
    }

    private void TrimCompletedSessions()
    {
        if (_sessions.Count < MaximumRetainedSessions)
        {
            return;
        }
        foreach (var session in _sessions.Values
            .Where(item => item.IsCompleted)
            .OrderBy(item => item.StartedAt)
            .Take(_sessions.Count - MaximumRetainedSessions + 1))
        {
            if (_sessions.TryRemove(session.QueryId, out var removed))
            {
                removed.Cancellation.Dispose();
            }
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Session
    {
        public Session(
            string queryId,
            PathQueryDto query,
            CancellationToken stopping)
        {
            QueryId = queryId;
            Query = query;
            Cancellation = CancellationTokenSource
                .CreateLinkedTokenSource(stopping);
        }

        public object Gate { get; } = new();
        public string QueryId { get; }
        public PathQueryDto Query { get; }
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public CancellationTokenSource Cancellation { get; }
        public List<PathProgressEventDto> Events { get; } = [];
        public TaskCompletionSource Changed { get; set; } = NewSignal();
        public Task? Worker { get; set; }
        public bool IsCompleted { get; set; }
    }
}
