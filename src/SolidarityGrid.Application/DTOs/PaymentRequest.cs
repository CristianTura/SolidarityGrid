namespace SolidarityGrid.Application.DTOs
{
    public sealed class PaymentRequest
    {
        public string ExternalTransactionId { get; init; } = null!;
        public decimal Amount { get; init; }
        public string Currency { get; init; } = null!;
    }
}