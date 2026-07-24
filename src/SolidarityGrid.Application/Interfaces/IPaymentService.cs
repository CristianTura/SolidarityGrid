using SolidarityGrid.Application.DTOs;

namespace SolidarityGrid.Application.Interfaces
{
    public interface IPaymentService
    {
        Task<PaymentResponse> ProcessPaymentAsync(PaymentRequest request, CancellationToken cancellationToken);
    }
}