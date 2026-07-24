using SolidarityGrid.Domain.Entities;

namespace SolidarityGrid.Application.Interfaces
{
    public interface IPaymentProcessor
    {
        Task ProcessTransactionAsync(Transaction transaction, CancellationToken cancellationToken);
    }
}