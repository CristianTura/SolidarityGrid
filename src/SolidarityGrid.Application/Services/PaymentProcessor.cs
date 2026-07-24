using Microsoft.Extensions.Logging;
using SolidarityGrid.Application.Interfaces;
using SolidarityGrid.Domain.Entities;

namespace SolidarityGrid.Application.Services
{
    public class PaymentProcessor : IPaymentProcessor
    {
        private readonly ITransactionRepository _repository;
        private readonly ILogger<PaymentProcessor> _logger;
        private readonly string _nodeName;

        public PaymentProcessor(ITransactionRepository repository, ILogger<PaymentProcessor> logger)
        {
            _repository = repository;
            _logger = logger;
            _nodeName = Environment.GetEnvironmentVariable("NODE_NAME") ?? "Unknown";
        }

        public async Task ProcessTransactionAsync(Transaction transaction, CancellationToken cancellationToken)
        {
            var delayMs = 10000;
            var totalSeconds = 10;
            var remainderMs = delayMs % 1000;
            var displaySeconds = totalSeconds + (remainderMs > 0 ? 1 : 0);

            _logger.LogInformation(
                "[{Node}] Processing {ExternalId} (~{TotalSeconds}s)...",
                _nodeName,
                transaction.ExternalTransactionId,
                displaySeconds);

            try
            {
                for (var second = 1; second <= totalSeconds; second++)
                {
                    await Task.Delay(1000, cancellationToken);

                    if (!await _repository.IsOwnedByAsync(transaction.Id, _nodeName, cancellationToken))
                    {
                        _logger.LogWarning(
                            "[{Node}] Lost ownership of {ExternalId}. Aborting local processing.",
                            _nodeName,
                            transaction.ExternalTransactionId);
                        return;
                    }

                    _logger.LogInformation(
                        "[{Node}] Processing {ExternalId}... {Second}/{TotalSeconds}s",
                        _nodeName,
                        transaction.ExternalTransactionId,
                        second,
                        displaySeconds);
                }

                if (remainderMs > 0)
                    await Task.Delay(remainderMs, cancellationToken);

                var completed = await _repository.TryCompleteIfOwnerAsync(transaction.Id, _nodeName, cancellationToken);
                if (!completed)
                {
                    _logger.LogWarning(
                        "[{Node}] Could not complete {ExternalId} — ownership lost or already finalized.",
                        _nodeName,
                        transaction.ExternalTransactionId);
                    return;
                }

                transaction.Complete();

                _logger.LogInformation(
                    "[{Node}] Transaction {ExternalId} completed.",
                    _nodeName,
                    transaction.ExternalTransactionId);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning(
                    "[{Node}] Processing {ExternalId} canceled (shutdown or request aborted). Leaving transaction for recovery.",
                    _nodeName,
                    transaction.ExternalTransactionId);
                throw;
            }
        }
    }
}
