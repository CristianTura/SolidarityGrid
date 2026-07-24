using Microsoft.Extensions.Logging;
using SolidarityGrid.Application.DTOs;
using SolidarityGrid.Application.Interfaces;
using SolidarityGrid.Domain.Entities;

namespace SolidarityGrid.Application.Services
{
    public class PaymentService : IPaymentService
    {
        private readonly ITransactionRepository _repository;
        private readonly ILogger<PaymentService> _logger;
        private readonly IPaymentProcessor _processor;
        private readonly string _nodeName;

        public PaymentService(ITransactionRepository repository, ILogger<PaymentService> logger, IPaymentProcessor processor)
        {
            _repository = repository;
            _logger = logger;
            _processor = processor;
            _nodeName = Environment.GetEnvironmentVariable("NODE_NAME") ?? "Unknown";
        }

        public async Task<PaymentResponse> ProcessPaymentAsync(PaymentRequest request, CancellationToken cancellationToken)
        {
            _logger.LogInformation("[{Node}] Payment {ExternalId} received.", _nodeName, request.ExternalTransactionId);

            var transaction = Transaction.Create(request.ExternalTransactionId, _nodeName);
            transaction.StartProcessing(_nodeName);

            var (added, existingOrNew) = await _repository.TryAddAsync(transaction, cancellationToken);
            if (!added)
            {
                _logger.LogInformation(
                    "[{Node}] Payment {ExternalId} already exists (status: {Status}, owner: {Owner}).",
                    _nodeName,
                    existingOrNew.ExternalTransactionId,
                    existingOrNew.Status,
                    existingOrNew.OwnerNode);

                if (existingOrNew.Status is TransactionStatus.Completed or TransactionStatus.Failed)
                    return ToResponse(existingOrNew);

                var terminal = await WaitForTerminalStatusAsync(
                    existingOrNew.ExternalTransactionId,
                    TimeSpan.FromSeconds(50),
                    cancellationToken);

                return ToResponse(terminal ?? existingOrNew);
            }

            try
            {
                await _processor.ProcessTransactionAsync(existingOrNew, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning(
                    "[{Node}] Payment {ExternalId} abandoned for recovery; signaling upstream retry.",
                    _nodeName,
                    existingOrNew.ExternalTransactionId);
                throw;
            }

            return ToResponse(existingOrNew);
        }

        private async Task<Transaction?> WaitForTerminalStatusAsync(
            string externalTransactionId,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var current = await _repository.GetByExternalTransactionIdAsync(
                    externalTransactionId,
                    cancellationToken);

                if (current is null)
                    return null;

                if (current.Status is TransactionStatus.Completed or TransactionStatus.Failed)
                {
                    _logger.LogInformation(
                        "[{Node}] Payment {ExternalId} finalized by {Owner} ({Status}).",
                        _nodeName,
                        externalTransactionId,
                        current.OwnerNode,
                        current.Status);
                    return current;
                }

                await Task.Delay(500, cancellationToken);
            }

            _logger.LogWarning(
                "[{Node}] Timed out waiting for recovery of {ExternalId}.",
                _nodeName,
                externalTransactionId);
            return null;
        }

        private static PaymentResponse ToResponse(Transaction transaction) =>
            new()
            {
                TransactionId = transaction.Id,
                Status = transaction.Status.ToString(),
                OwnerNode = transaction.OwnerNode
            };
    }
}
