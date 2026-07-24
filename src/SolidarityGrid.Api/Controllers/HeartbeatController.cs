using Microsoft.AspNetCore.Mvc;

namespace SolidarityGrid.Api.Controllers
{
    [ApiController]
    [Route("/heartbeat")]
    public class HeartbeatController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            var nodeName = Environment.GetEnvironmentVariable("NODE_NAME") ?? "Unknown";
            var version = Environment.GetEnvironmentVariable("APP_VERSION") ?? "1.0";

            return Ok(new
            {
                nodeName,
                status = "Alive",
                utcTime = DateTime.UtcNow,
                version
            });
        }
    }
}
