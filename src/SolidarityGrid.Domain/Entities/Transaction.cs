using System;

namespace SolidarityGrid.Domain.Entities
{
    public sealed class Transaction
    {
        public Guid Id { get; private set; }
        public string ExternalTransactionId { get; private set; } = null!;
        public TransactionStatus Status { get; private set; }
        public string OwnerNode { get; private set; } = null!;
        public DateTime CreatedAt { get; private set; }
        public DateTime UpdatedAt { get; private set; }
        public DateTime? ProcessingStartedAt { get; private set; }
        public DateTime? LastProcessingUpdateAt { get; private set; }

        private Transaction() { }

        // Factory for creation (domain rule centralization)
        public static Transaction Create(string externalTransactionId, string ownerNode)
        {
            if (string.IsNullOrWhiteSpace(externalTransactionId))
                throw new ArgumentException("externalTransactionId is required", nameof(externalTransactionId));
            if (string.IsNullOrWhiteSpace(ownerNode))
                throw new ArgumentException("ownerNode is required", nameof(ownerNode));

            var now = DateTime.UtcNow;
            return new Transaction
            {
                Id = Guid.NewGuid(),
                ExternalTransactionId = externalTransactionId,
                OwnerNode = ownerNode,
                Status = TransactionStatus.Pending,
                CreatedAt = now,
                UpdatedAt = now
            };
        }

        // Domain behaviour examples (ready to grow)
        public void StartProcessing(string ownerNode)
        {
            if (Status != TransactionStatus.Pending)
                throw new InvalidOperationException("Only pending transactions can be started.");

            Status = TransactionStatus.Processing;
            OwnerNode = ownerNode ?? throw new ArgumentNullException(nameof(ownerNode));
            ProcessingStartedAt = DateTime.UtcNow;
            LastProcessingUpdateAt = ProcessingStartedAt;
            UpdatedAt = DateTime.UtcNow;
        }

        public void UpdateProcessing()
        {
            if (Status != TransactionStatus.Processing)
                throw new InvalidOperationException("Transaction is not in processing state.");

            LastProcessingUpdateAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }

        public void Complete()
        {
            Status = TransactionStatus.Completed;
            UpdatedAt = DateTime.UtcNow;
        }

        public void Fail()
        {
            Status = TransactionStatus.Failed;
            UpdatedAt = DateTime.UtcNow;
        }
    }
}