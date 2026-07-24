using SolidarityGrid.Application.Interfaces;
using SolidarityGrid.Domain.Entities;
using SolidarityGrid.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SolidarityGrid.Infrastructure.Repositories
{
    public class TransactionRepository : ITransactionRepository
    {
        private readonly AppDbContext _db;

        public TransactionRepository(AppDbContext db)
        {
            _db = db;
        }

        public Task AddAsync(Transaction transaction, CancellationToken cancellationToken)
        {
            _db.Transactions.Add(transaction);
            return Task.CompletedTask;
        }

        public async Task<Transaction?> GetByExternalTransactionIdAsync(string externalTransactionId, CancellationToken cancellationToken)
        {
            return await _db.Transactions
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.ExternalTransactionId == externalTransactionId, cancellationToken);
        }

        public async Task<(bool Added, Transaction Transaction)> TryAddAsync(Transaction transaction, CancellationToken cancellationToken)
        {
            var existing = await GetByExternalTransactionIdAsync(transaction.ExternalTransactionId, cancellationToken);
            if (existing is not null)
                return (false, existing);

            await AddAsync(transaction, cancellationToken);
            try
            {
                await SaveChangesAsync(cancellationToken);
                return (true, transaction);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                _db.ChangeTracker.Clear();
                var duplicate = await GetByExternalTransactionIdAsync(transaction.ExternalTransactionId, cancellationToken);
                if (duplicate is null)
                    throw;

                return (false, duplicate);
            }
        }

        public Task UpdateAsync(Transaction transaction, CancellationToken cancellationToken)
        {
            _db.Transactions.Update(transaction);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            return _db.SaveChangesAsync(cancellationToken);
        }

        public async Task<List<Transaction>> GetProcessingTransactionsByOwnerAsync(string ownerNode, CancellationToken cancellationToken)
        {
            return await _db.Transactions
                .Where(t => t.Status == TransactionStatus.Processing && t.OwnerNode == ownerNode)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> TryClaimTransactionAsync(Guid id, string currentNode, string offlineNode, CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            var status = TransactionStatus.Processing.ToString();
            var affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE transactions
            SET ""OwnerNode"" = {currentNode}, ""UpdatedAt"" = {now}
            WHERE ""Id"" = {id} AND ""Status"" = {status} AND ""OwnerNode"" = {offlineNode}
            ", cancellationToken);

            return affected == 1;
        }

        public async Task<bool> TryCompleteIfOwnerAsync(Guid id, string ownerNode, CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;
            var processing = TransactionStatus.Processing.ToString();
            var completed = TransactionStatus.Completed.ToString();
            var affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE transactions
            SET ""Status"" = {completed}, ""UpdatedAt"" = {now}, ""LastProcessingUpdateAt"" = {now}
            WHERE ""Id"" = {id} AND ""Status"" = {processing} AND ""OwnerNode"" = {ownerNode}
            ", cancellationToken);

            return affected == 1;
        }

        public Task<bool> IsOwnedByAsync(Guid id, string ownerNode, CancellationToken cancellationToken)
        {
            return _db.Transactions
                .AsNoTracking()
                .AnyAsync(
                    t => t.Id == id
                         && t.OwnerNode == ownerNode
                         && t.Status == TransactionStatus.Processing,
                    cancellationToken);
        }

        public async Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
        {
            return await _db.Transactions.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        }

        private static bool IsUniqueViolation(DbUpdateException ex) =>
            ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation;
    }
}