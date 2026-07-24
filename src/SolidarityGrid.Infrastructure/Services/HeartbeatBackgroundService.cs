using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;

namespace SolidarityGrid.Infrastructure.Services
{
    internal class HeartbeatDto
    {
        public string? nodeName { get; set; }
        public string? status { get; set; }
        public DateTime utcTime { get; set; }
        public string? version { get; set; }
    }

    public class HeartbeatBackgroundService : BackgroundService
    {
        private readonly ILogger<HeartbeatBackgroundService> _logger;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly NodeRegistry _registry;
        private readonly IConfiguration _configuration;
        private readonly string _selfName;
        private readonly int _intervalMs;
        private readonly TimeSpan _timeout;
        private readonly int _missedProbesBeforeOffline;

        public HeartbeatBackgroundService(
            ILogger<HeartbeatBackgroundService> logger,
            IHttpClientFactory httpClientFactory,
            NodeRegistry registry,
            IConfiguration configuration)
        {
            _logger = logger;
            _httpClientFactory = httpClientFactory;
            _registry = registry;
            _configuration = configuration;

            _selfName = Environment.GetEnvironmentVariable("NODE_NAME") ?? "Unknown";

            _intervalMs = configuration.GetValue<int?>("Heartbeat:IntervalMs") ?? 1000;
            var timeoutSeconds = configuration.GetValue<int?>("Heartbeat:TimeoutSeconds") ?? 3;
            _timeout = TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds));
            _missedProbesBeforeOffline = configuration.GetValue<int?>("Heartbeat:MissedProbesBeforeOffline") ?? 3;

            // Initialize nodes from configuration
            var nodesSection = configuration.GetSection("Nodes");
            var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in nodesSection.GetChildren())
            {
                entries[child.Key] = child.Value ?? string.Empty;
            }
            _registry.InitializeNodes(entries);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var client = _httpClientFactory.CreateClient("heartbeat");
            while (!stoppingToken.IsCancellationRequested)
            {
                var nodes = _registry.GetSnapshot();

                var tasks = nodes
                    .Where(n => !string.Equals(n.NodeName, _selfName, StringComparison.OrdinalIgnoreCase))
                    .Select(node => ProbeNodeAsync(client, node, stoppingToken))
                    .ToArray();

                try
                {
                    await Task.WhenAll(tasks);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // shutdown requested
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "[{Self}] Error during heartbeat probing loop.", _selfName);
                }

                await Task.Delay(_intervalMs, stoppingToken);
            }
        }

        private async Task ProbeNodeAsync(HttpClient client, NodeInfo node, CancellationToken ct)
        {
            var url = node.Url?.TrimEnd('/') ?? string.Empty;
            if (string.IsNullOrWhiteSpace(url))
                return;

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(_timeout);

                var resp = await client.GetAsync($"{url}/heartbeat", cts.Token);
                if (!resp.IsSuccessStatusCode)
                {
                    if (_registry.RecordProbeFailure(node.NodeName, _missedProbesBeforeOffline))
                        _logger.LogWarning("[{Self}] Heartbeat timeout.\n{Node} is offline.", _selfName, node.NodeName);
                    return;
                }

                var content = await resp.Content.ReadAsStringAsync(cts.Token);
                var dto = JsonSerializer.Deserialize<HeartbeatDto>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var now = DateTime.UtcNow;

                if (dto?.nodeName is null)
                {
                    if (_registry.RecordProbeFailure(node.NodeName, _missedProbesBeforeOffline))
                        _logger.LogWarning("[{Self}] Heartbeat timeout.\n{Node} is offline.", _selfName, node.NodeName);
                    return;
                }

                var cameBackOnline = _registry.RecordProbeSuccess(dto.nodeName, now);
                if (cameBackOnline)
                    _logger.LogInformation("[{Self}] {Node} is online again.", _selfName, dto.nodeName);
            }
            catch (OperationCanceledException)
            {
                if (_registry.RecordProbeFailure(node.NodeName, _missedProbesBeforeOffline))
                    _logger.LogWarning("[{Self}] Heartbeat timeout.\n{Node} is offline.", _selfName, node.NodeName);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[{Self}] Error probing {NodeUrl}", _selfName, node.Url);
                if (_registry.RecordProbeFailure(node.NodeName, _missedProbesBeforeOffline))
                    _logger.LogWarning("[{Self}] Heartbeat timeout.\n{Node} is offline.", _selfName, node.NodeName);
            }
        }
    }
}