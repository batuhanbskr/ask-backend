namespace ASK.Application.Common.Interfaces;

public record ExchangeRateInfo(
    string BaseCurrency,
    string TargetCurrency,
    decimal Rate,
    string Source,
    DateTime UpdatedAt
);

public interface IExchangeRateService
{
    Task<ExchangeRateInfo> GetUsdToTryAsync(CancellationToken cancellationToken = default, bool forceRefresh = false);
}
