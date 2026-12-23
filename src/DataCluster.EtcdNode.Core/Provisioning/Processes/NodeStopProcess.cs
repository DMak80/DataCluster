using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

public enum NodeStopState { Running, StopRequested, Stopping, Stopped, StopFailed }

public sealed class NodeStopProcess(
    IContainerSelfStop selfStop,
    string nodeName,
    Func<TimeSpan>? tickInterval = null,
    ILogger<NodeStopProcess>? logger = null)
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _requested = new(0, 1);
    private NodeStopState _state = NodeStopState.Running;

    public NodeStopState State { get { lock (_sync) return _state; } }

    public void RequestStop()
    {
        lock (_sync)
        {
            if (_state == NodeStopState.Running)
                _state = NodeStopState.StopRequested;
        }
        try { _requested.Release(); }
        catch (SemaphoreFullException) { }
    }

    public async Task<NodeStopState> TickAsync(CancellationToken ct)
    {
        lock (_sync)
        {
            if (_state is NodeStopState.Running or NodeStopState.Stopped or NodeStopState.Stopping)
                return _state;
            _state = NodeStopState.Stopping;
        }

        var result = await selfStop.StopSelfAsync(nodeName, ct);
        lock (_sync)
        {
            if (result.IsSuccess)
            {
                _state = NodeStopState.Stopped;
                logger?.LogInformation("node stop: container {Node} stopped", nodeName);
            }
            else
            {
                _state = NodeStopState.StopFailed;
                logger?.LogError(result.Error, "node stop: docker-stop of {Node} failed: {Message}",
                    nodeName, result.Error?.Message);
            }
            return _state;
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _requested.WaitAsync(ct);
                while (!ct.IsCancellationRequested)
                {
                    var delay = tickInterval is null ? TimeSpan.FromSeconds(5) : tickInterval();
                    await Task.Delay(delay, ct);
                    var state = await TickAsync(ct);
                    if (state != NodeStopState.StopFailed)
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // штатная остановка хоста
        }
    }
}
