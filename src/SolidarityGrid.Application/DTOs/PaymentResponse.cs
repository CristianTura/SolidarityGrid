namespace SolidarityGrid.Application.DTOs
{
    public sealed class PaymentResponse
    {
        public Guid TransactionId { get; init; }
        public string Status { get; init; } = null!;
        public string OwnerNode { get; init; } = null!;
    }
}