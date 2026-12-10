using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace Viper.Desktop.Services;

internal sealed class MarketplaceClient : IDisposable
{
    private readonly HttpClient _http;
    public Uri BaseAddress { get; }

    public MarketplaceClient()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("VIPER_API_URL") ?? "http://localhost:5056/");
        _http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() })
        {
            BaseAddress = BaseAddress,
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public Task<T> GetAsync<T>(string route) => ReadAsync<T>(HttpMethod.Get, route);
    public Task<T> PostAsync<T>(string route, object value) => ReadAsync<T>(HttpMethod.Post, route, value);
    public Task PutAsync(string route, object? value = null) => WriteAsync(HttpMethod.Put, route, value);
    public Task PostAsync(string route, object? value = null) => WriteAsync(HttpMethod.Post, route, value);
    public Task DeleteAsync(string route) => WriteAsync(HttpMethod.Delete, route);

    private async Task<T> ReadAsync<T>(HttpMethod method, string route, object? value = null)
    {
        using var request = CreateRequest(method, route, value);
        using var response = await _http.SendAsync(request);
        await CheckAsync(response);
        return await response.Content.ReadFromJsonAsync<T>() ?? throw new InvalidDataException("Пустой ответ от API.");
    }

    private async Task WriteAsync(HttpMethod method, string route, object? value = null)
    {
        using var request = CreateRequest(method, route, value);
        using var response = await _http.SendAsync(request);
        await CheckAsync(response);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string route, object? value) =>
        new(method, $"api/{route}") { Content = value is null ? null : JsonContent.Create(value) };

    private static async Task CheckAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        var error = $"API вернул ошибку {(int)response.StatusCode}.";
        try
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (body.RootElement.TryGetProperty("detail", out var detail) && detail.GetString() is { } message)
                error = message;
        }
        catch (JsonException)
        {
            // HTTP status is enough when the response has no problem details.
        }

        throw new HttpRequestException(error, null, response.StatusCode);
    }

    public void Dispose() => _http.Dispose();
}
