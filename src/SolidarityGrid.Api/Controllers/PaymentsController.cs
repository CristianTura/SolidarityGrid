using Microsoft.AspNetCore.Mvc;
using SolidarityGrid.Application.DTOs;
using SolidarityGrid.Application.Interfaces;

namespace SolidarityGrid.Api.Controllers
{
    [ApiController]
    [Route("/pay")]
    public class PaymentsController : ControllerBase
    {
        private readonly IPaymentService _paymentService;
        private readonly IHostApplicationLifetime _lifetime;

        public PaymentsController(IPaymentService paymentService, IHostApplicationLifetime lifetime)
        {
            _paymentService = paymentService;
            _lifetime = lifetime;
        }

        [HttpPost]
        public async Task<ActionResult<PaymentResponse>> Post([FromBody] PaymentRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request?.ExternalTransactionId))
                return BadRequest(new { error = "ExternalTransactionId is required." });

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetime.ApplicationStopping);

            try
            {
                var response = await _paymentService.ProcessPaymentAsync(request, linkedCts.Token);
                return Ok(response);
            }
            catch (OperationCanceledException) when (_lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Node shutting down." });
            }
        }
    }
}
