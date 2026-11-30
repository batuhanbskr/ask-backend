using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using ASK.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace ASK.Infrastructure.Services;

/// <summary>
/// Canlı USD/TRY döviz kuru servisi.
/// 15 dakikalık bellek içi önbellek ve çoklu kaynak yedekliliği (ExchangeRate-API -> Frankfurter -> TCMB) kullanır.
/// </summary>
public class ExchangeRateService(ILogger<ExchangeRateService> logger) : IExchangeRateService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private ExchangeRateInfo? _cached;
    private DateTime _expiresAt = DateTime.MinValue;

    static ExchangeRateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("ASK-B2B-Portal/1.0");
    }

    public async Task<ExchangeRateInfo> GetUsdToTryAsync(CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        if (!forceRefresh && _cached is not null && DateTime.UtcNow < _expiresAt)
        {
            return _cached;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh && _cached is not null && DateTime.UtcNow < _expiresAt)
            {
                return _cached;
            }

            var fetched =
                await TryFetchFromOpenErApiAsync(cancellationToken) ??
                await TryFetchFromFrankfurterAsync(cancellationToken) ??
                await TryFetchFromTcmbAsync(cancellationToken);

            if (fetched is not null)
            {
                _cached = fetched;
                _expiresAt = DateTime.UtcNow.Add(CacheDuration);
                logger.LogInformation("USD/TRY kuru güncellendi: {Rate} ({Source})", fetched.Rate, fetched.Source);
                return fetched;
            }

            if (_cached is not null)
            {
                logger.LogWarning("Canlı kur çekilemedi, önbellekteki son geçerli kur kullanılıyor: {Rate}", _cached.Rate);
                _expiresAt = DateTime.UtcNow.AddMinutes(2);
                return _cached;
            }

            throw new InvalidOperationException("Anlık USD/TRY döviz kuru şu anda alınamıyor. Lütfen kısa süre sonra tekrar deneyiniz.");
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<ExchangeRateInfo?> TryFetchFromOpenErApiAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync("https://open.er-api.com/v6/latest/USD", ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("rates", out var rates) &&
                rates.TryGetProperty("TRY", out var tryElem) &&
                tryElem.TryGetDecimal(out var rate) &&
                rate > 1m)
            {
                return new ExchangeRateInfo("USD", "TRY", Math.Round(rate, 4), "Anlık Piyasa", DateTime.UtcNow);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("open.er-api kur çekme hatası: {Message}", ex.Message);
        }
        return null;
    }

    private async Task<ExchangeRateInfo?> TryFetchFromFrankfurterAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync("https://api.frankfurter.app/latest?from=USD&to=TRY", ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("rates", out var rates) &&
                rates.TryGetProperty("TRY", out var tryElem) &&
                tryElem.TryGetDecimal(out var rate) &&
                rate > 1m)
            {
                return new ExchangeRateInfo("USD", "TRY", Math.Round(rate, 4), "ECB", DateTime.UtcNow);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("Frankfurter kur çekme hatası: {Message}", ex.Message);
        }
        return null;
    }

    private async Task<ExchangeRateInfo?> TryFetchFromTcmbAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync("https://www.tcmb.gov.tr/kurlar/today.xml", ct);
            if (!resp.IsSuccessStatusCode) return null;

            var xmlStr = await resp.Content.ReadAsStringAsync(ct);
            var doc = XDocument.Parse(xmlStr);
            var usd = doc.Descendants("Currency")
                .FirstOrDefault(c => string.Equals(c.Attribute("Kod")?.Value, "USD", StringComparison.OrdinalIgnoreCase));

            var sellingText = usd?.Element("ForexSelling")?.Value ?? usd?.Element("BanknoteSelling")?.Value;
            if (!string.IsNullOrWhiteSpace(sellingText) &&
                decimal.TryParse(sellingText.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var rate) &&
                rate > 1m)
            {
                return new ExchangeRateInfo("USD", "TRY", Math.Round(rate, 4), "TCMB", DateTime.UtcNow);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("TCMB kur çekme hatası: {Message}", ex.Message);
        }
        return null;
    }
}
