using System.Text.Json;

namespace EzioHost.Servicos;

/// <summary>Temperatura atual de Goiânia pela API pública do Open-Meteo.</summary>
public sealed class Clima
{
    private const string Url = "https://api.open-meteo.com/v1/forecast?latitude=-16.6869&longitude=-49.2648&current_weather=true";

    private readonly HttpClient _http;

    public Clima(HttpClient http) => _http = http;

    /// <summary>Ex.: "27.4°C", ou "sem dados" se a consulta falhar.</summary>
    public async Task<string> TemperaturaGoianiaAsync()
    {
        try
        {
            var json = await _http.GetStringAsync(Url);
            using var doc = JsonDocument.Parse(json);
            double temp = doc.RootElement.GetProperty("current_weather").GetProperty("temperature").GetDouble();
            return $"{temp}°C";
        }
        catch (Exception ex) { Console.WriteLine($"[CLIMA] Falha: {ex.Message}"); return "sem dados"; }
    }
}
