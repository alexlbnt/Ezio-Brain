using System.Text.Json;

namespace EzioHost.Servicos;

/// <summary>Temperatura atual de Goiânia pela API pública do Open-Meteo, com cache do último sucesso.</summary>
public sealed class Clima
{
    private const string Url = "https://api.open-meteo.com/v1/forecast?latitude=-16.6869&longitude=-49.2648&current_weather=true";
    private static readonly TimeSpan Validade = TimeSpan.FromMinutes(15);

    private readonly HttpClient _http;
    private readonly TimeProvider _relogio;

    // Só sucesso entra aqui; "sem dados" nunca é guardado, para a próxima chamada tentar de novo.
    private string? _cache;
    private DateTimeOffset _cacheEm;

    public Clima(HttpClient http, TimeProvider relogio)
    {
        _http = http;
        _relogio = relogio;
    }

    /// <summary>O que já se sabe, sem consultar nada; null se não houver dado recente.</summary>
    public string? Recente => _cache != null && _relogio.GetUtcNow() - _cacheEm < Validade * 2 ? _cache : null;

    /// <summary>Ex.: "27,4°C", ou "sem dados" se a consulta falhar.</summary>
    public async Task<string> TemperaturaGoianiaAsync()
    {
        if (_cache != null && _relogio.GetUtcNow() - _cacheEm < Validade) return _cache;

        try
        {
            var json = await _http.GetStringAsync(Url);
            using var doc = JsonDocument.Parse(json);
            double temp = doc.RootElement.GetProperty("current_weather").GetProperty("temperature").GetDouble();
            // pt-BR explícito: é o texto que o usuário ouve e vê ("31,2°C"), independente do idioma do Windows.
            _cache = string.Create(new System.Globalization.CultureInfo("pt-BR"), $"{temp}°C");
            _cacheEm = _relogio.GetUtcNow();
            return _cache;
        }
        catch (Exception ex) { Console.WriteLine($"[CLIMA] Falha: {ex.Message}"); return "sem dados"; }
    }
}
