using System.Net;
using System.Text.Json;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Providers;

public abstract class WeatherHttpClient(HttpClient client) : IWeatherProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public abstract WeatherProviderId Id { get; }
    public abstract Task<WeatherReading> GetWeatherAsync(City city, CancellationToken cancellationToken);

    protected void RequireKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new WeatherProviderException(Id, ProviderFailureKind.Configuration,
                $"The API key for {Id} is missing. Configure it using Manage User Secrets.");
    }

    protected async Task<T> GetJsonAsync<T>(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var transient = status is 408 or 429 or 500 or 502 or 503 or 504;
                var retryAfter = response.Headers.RetryAfter?.Delta;
                if (retryAfter is null && response.Headers.RetryAfter?.Date is { } date)
                    retryAfter = date - DateTimeOffset.UtcNow;
                if (retryAfter < TimeSpan.Zero) retryAfter = TimeSpan.Zero;

                // Do not include request URLs, API keys, or response bodies in errors.
                throw new WeatherProviderException(Id,
                    transient ? ProviderFailureKind.Transient : ProviderFailureKind.Configuration,
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? $"{Id}: access denied. Check the API key and account plan."
                        : $"{Id}: the provider returned HTTP {status}.",
                    status, retryAfter);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken)
                ?? throw InvalidData();
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new WeatherProviderException(Id, ProviderFailureKind.Transient,
                $"{Id}: could not connect to the provider.");
        }
        catch (JsonException)
        {
            throw InvalidData();
        }
    }

    protected WeatherProviderException InvalidData() => new(Id, ProviderFailureKind.InvalidData,
        $"{Id}: the response does not contain valid weather data.");

    protected WeatherReading Reading(City city, double? temperature, int? humidity,
        double? windKph, long? observedEpoch)
    {
        if (temperature is not { } temp || !double.IsFinite(temp)
            || humidity is not { } hum || hum is < 0 or > 100
            || windKph is not { } wind || !double.IsFinite(wind) || wind < 0
            || observedEpoch is not > 0)
            throw InvalidData();

        try
        {
            return new(city.Name, temp, hum, Math.Round(wind, 2),
                DateTimeOffset.FromUnixTimeSeconds(observedEpoch.Value), Id);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw InvalidData();
        }
    }
}
