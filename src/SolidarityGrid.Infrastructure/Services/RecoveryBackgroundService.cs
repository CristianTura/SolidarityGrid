using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using SolidarityGrid.Infrastructure;
using SolidarityGrid.Application.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace SolidarityGrid.Infrastructure.Services
{
    public class RecoveryBackgroundService : BackgroundService
    {
        private readonly ILogger<RecoveryBackgroundService> _logger;
        private readonly NodeRegistry _registry;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly string _selfName;
        private readonly int _intervalMs;

        public RecoveryBackgroundService(
            ILogger<RecoveryBackgroundService> logger,
            NodeRegistry registry,
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration)
        {
            _logger = logger;
            _registry = registry;
            _scopeFactory = scopeFactory;
            _selfName = Environment.GetEnvironmentVariable("NODE_NAME") ?? "Unknown";
            _intervalMs = configuration.GetValue<int?>("Heartbeat:IntervalMs") ?? 1000;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var offlineNodes = _registry.GetSnapshot()
                    .Where(n => !string.Equals(n.NodeName, _selfName, StringComparison.OrdinalIgnoreCase) && !n.IsAlive)
                    .ToList();

                if (offlineNodes.Any())
                {
                    foreach (var offline in offlineNodes)
                    {
                        try
                        {
                            using var scope = _scopeFactory.CreateScope();
                            var repository = scope.ServiceProvider.GetRequiredService<ITransactionRepository>();
                            var processor = scope.ServiceProvider.GetRequiredService<IPaymentProcessor>();

                            var orphans = await repository.GetProcessingTransactionsByOwnerAsync(offline.NodeName, stoppingToken);
                            if (orphans.Count == 0)
                                continue;

                            _logger.LogWarning(
                                "[{Self}] Found {Count} orphan transaction(s) from {Offline}.",
                                _selfName,
                                orphans.Count,
                                offline.NodeName);

                            foreach (var orphan in orphans)
                            {
                                var claimed = await repository.TryClaimTransactionAsync(orphan.Id, _selfName, offline.NodeName, stoppingToken);
                                if (claimed)
                                {
                                    _logger.LogInformation("[{Self}] Transaction {External} claimed.", _selfName, orphan.ExternalTransactionId);

                                    var claimedTx = await repository.GetByIdAsync(orphan.Id, stoppingToken);
                                    if (claimedTx == null)
                                    {
                                        _logger.LogWarning("[{Self}] Claimed transaction {External} not found after claim.", _selfName, orphan.ExternalTransactionId);
                                        continue;
                                    }

                                    _logger.LogInformation("[{Self}] Processing {External}...", _selfName, claimedTx.ExternalTransactionId);
                                    try
                                    {
                                        await processor.ProcessTransactionAsync(claimedTx, stoppingToken);
                                    }
                                    catch (OperationCanceledException)
                                    {
                                        _logger.LogWarning("[{Self}] Processing {External} canceled.", _selfName, claimedTx.ExternalTransactionId);
                                    }
                                }
                                else
                                {
                                    _logger.LogInformation("[{Self}] Transaction {External} was already claimed by another node.", _selfName, orphan.ExternalTransactionId);
                                }
                            }
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogError(ex, "[{Self}] Recovery failed for offline node {Offline}.", _selfName, offline.NodeName);
                        }
                    }
                }

                await Task.Delay(_intervalMs, stoppingToken);
            }
        }
    }
}