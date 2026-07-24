using SolidarityGrid.Domain.Entities;

namespace SolidarityGrid.Application.Interfaces
{
    public interface ITransactionRepository
    {
        Task AddAsync(Transaction transaction, CancellationToken cancellationToken);
        Task<Transaction?> GetByExternalTransactionIdAsync(string externalTransactionId, CancellationToken cancellationToken);
        Task<(bool Added, Transaction Transaction)> TryAddAsync(Transaction transaction, CancellationToken cancellationToken);
        Task UpdateAsync(Transaction transaction, CancellationToken cancellationToken);
        Task SaveChangesAsync(CancellationToken cancellationToken);
        Task<List<Transaction>> GetProcessingTransactionsByOwnerAsync(string ownerNode, CancellationToken cancellationToken);
        Task<bool> TryClaimTransactionAsync(Guid id, string currentNode, string offlineNode, CancellationToken cancellationToken);
        Task<bool> TryCompleteIfOwnerAsync(Guid id, string ownerNode, CancellationToken cancellationToken);
        Task<bool> IsOwnedByAsync(Guid id, string ownerNode, CancellationToken cancellationToken);
        Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    }
}