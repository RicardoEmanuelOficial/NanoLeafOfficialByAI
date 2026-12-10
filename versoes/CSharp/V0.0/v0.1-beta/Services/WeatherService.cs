using System.Globalization;
using System.Text.Json;

namespace NanoLeaf;

/// <summary>
/// Clima atual, via Open-Meteo (gratuito, sem chave). O local vem da cidade digitada nas configurações;
/// se ela estiver vazia, é detectado pelo IP, tentando até três serviços diferentes.
/// Quando algo falha, o motivo fica em Error (as configurações mostram) em vez de o clima só "sumir".
/// </summary>
internal static class WeatherService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly record struct GeoPlace(double Lat, double Lon, string Name);

    private sealed class WeatherException : Exception
    {
        public WeatherException(string message) : base(message)
        {
        }
    }

    /// <summary>Texto pronto para mostrar, como "⛅ 24°C"; null quando desativado ou indisponível.</summary>
    public static string? Text { get; private set; }

    /// <summary>Por que o clima não está disponível (null se está tudo certo ou se está desativado).</summary>
    public static string? Error { get; private set; }

    /// <summary>Disparado (na thread da interface) sempre que Text ou Error mudam.</summary>
    public static event Action? Changed;

    private static int _generation;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        // Alguns serviços recusam pedidos sem identificação.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NanoLeaf/0.1");
        return client;
    }

    // Só vale o resultado da busca mais recente (se o usuário mudar a cidade no meio de uma busca, a antiga é ignorada).
    private static void Publish(int generation, string? text, string? error)
    {
        if (generation != _generation) return;

        Text = text;
        Error = error;
        Changed?.Invoke();
    }

    /// <param name="resolveAgain">Descarta o local guardado e procura de novo (cidade nova ou vazia).</param>
    public static async Task RefreshAsync(AppSettings settings, bool resolveAgain = false)
    {
        var generation = ++_generation;

        if (!settings.ShowWeather)
        {
            Publish(generation, null, null);
            return;
        }

        try
        {
            if (resolveAgain)
            {
                settings.WeatherLat = null;
                settings.WeatherLon = null;
                settings.WeatherPlace = null;
            }

            if (settings.WeatherLat is null || settings.WeatherLon is null)
            {
                var found = string.IsNullOrWhiteSpace(settings.WeatherCity)
                    ? await DetectByIpAsync()
                    : await GeocodeAsync(settings.WeatherCity.Trim());

                settings.WeatherLat = found.Lat;
                settings.WeatherLon = found.Lon;
                settings.WeatherPlace = found.Name;
                settings.Save();
            }

            var url = "https://api.open-meteo.com/v1/forecast"
                      + $"?latitude={settings.WeatherLat!.Value.ToString(Inv)}"
                      + $"&longitude={settings.WeatherLon!.Value.ToString(Inv)}"
                      + "&current=temperature_2m,weather_code&timezone=auto";

            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("current", out var current))
                throw new WeatherException("resposta inesperada do serviço de clima");

            var temperature = current.GetProperty("temperature_2m").GetDouble();
            var code = current.GetProperty("weather_code").GetInt32();

            Publish(generation, $"{Icon(code)} {Math.Round(temperature).ToString("0", Inv)}°C", null);
        }
        catch (WeatherException ex)
        {
            Publish(generation, null, ex.Message);
        }
        catch (TaskCanceledException)
        {
            Publish(generation, null, "o serviço demorou demais para responder");
        }
        catch (HttpRequestException ex)
        {
            Publish(generation, null, "sem conexão com a internet (" + ex.Message + ")");
        }
        catch (Exception ex)
        {
            Publish(generation, null, ex.Message);
        }
    }

    // Procura uma cidade pelo nome.
    private static async Task<GeoPlace> GeocodeAsync(string city)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search"
                  + $"?name={Uri.EscapeDataString(city)}&count=1&language=pt&format=json";

        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            throw new WeatherException($"cidade “{city}” não encontrada");

        var first = results[0];
        return new GeoPlace(
            ReadNumber(first.GetProperty("latitude")),
            ReadNumber(first.GetProperty("longitude")),
            JoinPlace(Str(first, "name") ?? city, Str(first, "country")));
    }

    // Local aproximado pelo IP, usado só quando nenhuma cidade foi digitada. Tenta um serviço de cada vez.
    private static async Task<GeoPlace> DetectByIpAsync()
    {
        var providers = new (string Name, Func<Task<GeoPlace?>> Run)[]
        {
            ("ipwho.is", () => FromIpWhoAsync()),
            ("geojs.io", () => FromGeoJsAsync()),
            ("ipapi.co", () => FromIpApiAsync()),
        };

        var failures = new List<string>();

        foreach (var (name, run) in providers)
        {
            try
            {
                var place = await run();
                if (place is { } found) return found;

                failures.Add($"{name}: sem resposta válida");
            }
            catch (TaskCanceledException)
            {
                failures.Add($"{name}: demorou demais");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
            }
        }

        throw new WeatherException(
            "não consegui descobrir sua localização pela conexão (" + string.Join("; ", failures)
            + "). Digite o nome da sua cidade abaixo");
    }

    private static async Task<GeoPlace?> FromIpWhoAsync()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://ipwho.is/"));
        var root = doc.RootElement;

        if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False)
            return null;

        return new GeoPlace(
            ReadNumber(root.GetProperty("latitude")),
            ReadNumber(root.GetProperty("longitude")),
            JoinPlace(Str(root, "city"), Str(root, "country")));
    }

    private static async Task<GeoPlace?> FromGeoJsAsync()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://get.geojs.io/v1/ip/geo.json"));
        var root = doc.RootElement; // aqui latitude e longitude vêm como texto

        return new GeoPlace(
            ReadNumber(root.GetProperty("latitude")),
            ReadNumber(root.GetProperty("longitude")),
            JoinPlace(Str(root, "city"), Str(root, "country")));
    }

    private static async Task<GeoPlace?> FromIpApiAsync()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://ipapi.co/json/"));
        var root = doc.RootElement;

        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.True)
            return null;

        return new GeoPlace(
            ReadNumber(root.GetProperty("latitude")),
            ReadNumber(root.GetProperty("longitude")),
            JoinPlace(Str(root, "city"), Str(root, "country_name")));
    }

    private static double ReadNumber(JsonElement element) =>
        element.ValueKind == JsonValueKind.String
            ? double.Parse(element.GetString()!, Inv)
            : element.GetDouble();

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string JoinPlace(string? city, string? country) =>
        string.Join(", ", new[] { city, country }.Where(s => !string.IsNullOrEmpty(s)));

    // Código WMO do tempo → emoji.
    private static string Icon(int code) => code switch
    {
        0 => "☀️",
        1 or 2 => "⛅",
        3 => "☁️",
        45 or 48 => "🌫️",
        >= 51 and <= 57 => "🌦️",
        >= 61 and <= 67 => "🌧️",
        >= 71 and <= 77 => "❄️",
        >= 80 and <= 82 => "🌧️",
        85 or 86 => "❄️",
        >= 95 => "⛈️",
        _ => "🌡️",
    };
}
