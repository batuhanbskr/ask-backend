using ASK.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ask_backend.Controllers;

[ApiController]
[Route("api/exchange-rate")]
public class ExchangeRateController(IExchangeRateService exchangeRateService) : ControllerBase
{
    /// <summary>Anlık USD/TRY döviz kurunu döndürür.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetUsdToTry([FromQuery] bool refresh = false, CancellationToken cancellationToken = default)
    {
        var rateInfo = await exchangeRateService.GetUsdToTryAsync(cancellationToken, forceRefresh: refresh);
        return Ok(new { success = true, data = rateInfo });
    }
}
