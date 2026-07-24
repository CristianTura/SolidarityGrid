using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace SolidarityGrid.Infrastructure
{
    public class NodeInfo
    {
        public string NodeName { get; init; } = string.Empty;
        public string Url { get; init; } = string.Empty;
        public bool IsAlive { get; init; }
        public DateTime LastHeartbeatUtc { get; init; }
    }

    public class NodeRegistry
    {
        private readonly ConcurrentDictionary<string, NodeInfo> _nodes = new();
        private readonly ConcurrentDictionary<string, int> _missedProbes = new();

        public void InitializeNodes(IDictionary<string, string> nodes)
        {
            foreach (var kv in nodes)
            {
                _nodes.AddOrUpdate(kv.Key,
                    _ => new NodeInfo
                    {
                        NodeName = kv.Key,
                        Url = kv.Value,
                        IsAlive = false,
                        LastHeartbeatUtc = DateTime.MinValue
                    },
                    (_, existing) => new NodeInfo
                    {
                        NodeName = kv.Key,
                        Url = kv.Value,
                        IsAlive = existing.IsAlive,
                        LastHeartbeatUtc = existing.LastHeartbeatUtc
                    });
            }
        }

        public IReadOnlyCollection<NodeInfo> GetSnapshot()
        {
            return _nodes.Values.ToList().AsReadOnly();
        }

        // Returns true if transitioned from offline -> online
        public bool RecordProbeSuccess(string nodeName, DateTime utcNow)
        {
            _missedProbes.TryRemove(nodeName, out _);
            return MarkOnline(nodeName, utcNow);
        }

        // Returns true if transitioned from online -> offline
        public bool RecordProbeFailure(string nodeName, int maxMissedBeforeOffline)
        {
            if (!_nodes.TryGetValue(nodeName, out var existing) || !existing.IsAlive)
                return false;

            var missed = _missedProbes.AddOrUpdate(nodeName, 1, (_, count) => count + 1);
            if (missed < maxMissedBeforeOffline)
                return false;

            var updated = new NodeInfo
            {
                NodeName = existing.NodeName,
                Url = existing.Url,
                IsAlive = false,
                LastHeartbeatUtc = existing.LastHeartbeatUtc
            };

            return _nodes.TryUpdate(nodeName, updated, existing);
        }

        // Returns true if state transitioned from offline -> online
        public bool UpdateHeartbeat(string nodeName, DateTime utcNow)
        {
            return _nodes.AddOrUpdate(nodeName,
                _ => new NodeInfo
                {
                    NodeName = nodeName,
                    Url = string.Empty,
                    IsAlive = true,
                    LastHeartbeatUtc = utcNow
                },
                (_, existing) =>
                {
                    var wasAlive = existing.IsAlive;
                    var updated = new NodeInfo
                    {
                        NodeName = existing.NodeName,
                        Url = existing.Url,
                        IsAlive = true,
                        LastHeartbeatUtc = utcNow
                    };
                    return updated;
                }).IsAlive;
        }

        // Returns true if changed to offline now
        public bool MarkOfflineIfStale(string nodeName, TimeSpan staleThreshold)
        {
            if (!_nodes.TryGetValue(nodeName, out var existing))
                return false;

            if (!existing.IsAlive)
                return false;

            if (existing.LastHeartbeatUtc == DateTime.MinValue)
                return false;

            if (DateTime.UtcNow - existing.LastHeartbeatUtc <= staleThreshold)
                return false;

            var updated = new NodeInfo
            {
                NodeName = existing.NodeName,
                Url = existing.Url,
                IsAlive = false,
                LastHeartbeatUtc = existing.LastHeartbeatUtc
            };

            return _nodes.TryUpdate(nodeName, updated, existing);
        }

        // Returns true if transitioned from offline -> online
        public bool MarkOnline(string nodeName, DateTime utcNow)
        {
            if (!_nodes.TryGetValue(nodeName, out var existing))
                return UpdateHeartbeat(nodeName, utcNow);

            if (existing.IsAlive)
            {
                // just update timestamp
                var updated = new NodeInfo
                {
                    NodeName = existing.NodeName,
                    Url = existing.Url,
                    IsAlive = true,
                    LastHeartbeatUtc = utcNow
                };
                return _nodes.TryUpdate(nodeName, updated, existing) ? false : false;
            }
            else
            {
                var updated = new NodeInfo
                {
                    NodeName = existing.NodeName,
                    Url = existing.Url,
                    IsAlive = true,
                    LastHeartbeatUtc = utcNow
                };
                return _nodes.TryUpdate(nodeName, updated, existing);
            }
        }
    }
}