using System.Net;
using System.Text;
using System.Text.Json;

namespace EzioHost.Servicos;

/// <summary>Cliente HTTP do Google Gemini. Devolve sempre um texto pronto para ser falado, marcando se é uma mensagem de falha.</summary>
public sealed class Gemini
{
    private const string PromptSistema =
        "SYSTEM: Você é o Ezio, IA do Alex. Responda em Português do Brasil. Fale de forma FLUIDA, como uma pessoa real, não como um robô. Use frases curtas. Não use asteriscos.";

    private readonly HttpClient _http;
    private readonly string? _apiKey;
    private readonly string _modelo;
    private readonly string _url;

    public Gemini(HttpClient http, string? apiKey, string modelo)
    {
        _http = http;
        _apiKey = apiKey;
        _modelo = modelo;
        _url = $"https://generativelanguage.googleapis.com/v1beta/models/{modelo}:generateContent";
    }

    public bool Configurado => !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<RespostaGemini> PerguntarAsync(string promptDoUsuario)
    {
        if (!Configurado)
        {
            Console.WriteLine("[GEMINI] Chave não configurada.");
            return new RespostaGemini("Minha chave do Gemini não está configurada.", true);
        }
        try
        {
            var requestData = new { contents = new[] { new { parts = new[] { new { text = $"{PromptSistema}\nCONTEXTO: {promptDoUsuario}" } } } } };
            using var request = new HttpRequestMessage(HttpMethod.Post, _url)
            {
                Content = new StringContent(JsonSerializer.Serialize(requestData), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-goog-api-key", _apiKey); // no header, não na URL
            using var response = await _http.SendAsync(request);
            string corpo = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(corpo);
                if (doc.RootElement.TryGetProperty("candidates", out var candidates)
                    && candidates.GetArrayLength() > 0
                    && candidates[0].TryGetProperty("content", out var content)
                    && content.TryGetProperty("parts", out var parts)
                    && parts.GetArrayLength() > 0)
                {
                    string? texto = parts[0].GetProperty("text").GetString();
                    if (!string.IsNullOrWhiteSpace(texto))
                    {
                        Console.WriteLine($"[GEMINI] OK ({_modelo}): {texto.Trim()}");
                        return new RespostaGemini(texto, false);
                    }
                }
                Console.WriteLine($"[GEMINI] Resposta sem texto (possível bloqueio de conteúdo): {corpo}");
                return new RespostaGemini("Não consegui formular uma resposta.", true);
            }

            Console.WriteLine($"[GEMINI] HTTP {(int)response.StatusCode}: {ExtrairErro(corpo)}");
            if ((int)response.StatusCode == 429) return new RespostaGemini("Estou processando muita informação. Aguarde.", true);
            if (corpo.Contains("API_KEY_INVALID") || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new RespostaGemini("Minha chave do Gemini é inválida.", true);
            return new RespostaGemini("O Gemini retornou um erro.", true);
        }
        catch (TaskCanceledException) { Console.WriteLine("[GEMINI] Tempo esgotado."); return new RespostaGemini("O Gemini demorou demais para responder.", true); }
        catch (HttpRequestException ex) { Console.WriteLine($"[GEMINI] Falha de rede: {ex.Message}"); return new RespostaGemini("Erro de conexão.", true); }
        catch (Exception ex) { Console.WriteLine($"[GEMINI] Erro inesperado: {ex.Message}"); return new RespostaGemini("Erro ao falar com o Gemini.", true); }
    }

    private static string ExtrairErro(string corpo)
    {
        try
        {
            using var doc = JsonDocument.Parse(corpo);
            return doc.RootElement.GetProperty("error").GetProperty("message").GetString() ?? corpo;
        }
        catch { return corpo; }
    }
}

/// <summary>Texto para falar; <paramref name="Falhou"/> indica que é uma mensagem de erro, não uma resposta.</summary>
public sealed record RespostaGemini(string Texto, bool Falhou);
