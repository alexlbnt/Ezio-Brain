using System.Net;
using System.Text;
using System.Text.Json;

namespace EzioHost.Servicos;

/// <summary>Cliente HTTP do Google Gemini (cérebro de reserva). Devolve sempre um texto pronto para ser falado, marcando se é uma mensagem de falha.</summary>
public sealed class Gemini : ICerebro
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

    public string Nome => "Gemini";
    public bool Configurado => !string.IsNullOrWhiteSpace(_apiKey);

    public Task<RespostaCerebro> PerguntarAsync(string promptDoUsuario) =>
        EnviarAsync(new { contents = new[] { new { parts = new[] { new { text = $"{PromptSistema}\nCONTEXTO: {promptDoUsuario}" } } } } });

    // O Gemini responde de uma vez: o texto todo vai num único trecho. Como reserva, não usa ferramentas.
    public async Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
    {
        var resposta = await EnviarAsync(new
        {
            system_instruction = new { parts = new[] { new { text = PersonalidadeEzio.ParaConversa(contexto) } } },
            contents = historico.Select(t => new { role = t.DoUsuario ? "user" : "model", parts = new[] { new { text = t.Texto } } }).ToArray(),
        });
        if (!resposta.Falhou) aoTrecho(resposta.Texto);
        return resposta;
    }

    private async Task<RespostaCerebro> EnviarAsync(object requestData)
    {
        if (!Configurado)
        {
            Console.WriteLine("[GEMINI] Chave não configurada.");
            return new RespostaCerebro("Minha chave do Gemini não está configurada.", true);
        }
        try
        {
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
                        return new RespostaCerebro(texto, false);
                    }
                }
                Console.WriteLine($"[GEMINI] Resposta sem texto (possível bloqueio de conteúdo): {corpo}");
                return new RespostaCerebro("Não consegui formular uma resposta.", true);
            }

            Console.WriteLine($"[GEMINI] HTTP {(int)response.StatusCode}: {ExtrairErro(corpo)}");
            if ((int)response.StatusCode == 429) return new RespostaCerebro("Estou processando muita informação. Aguarde.", true);
            if (corpo.Contains("API_KEY_INVALID") || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new RespostaCerebro("Minha chave do Gemini é inválida.", true);
            return new RespostaCerebro("O Gemini retornou um erro.", true);
        }
        catch (TaskCanceledException) { Console.WriteLine("[GEMINI] Tempo esgotado."); return new RespostaCerebro("O Gemini demorou demais para responder.", true); }
        catch (HttpRequestException ex) { Console.WriteLine($"[GEMINI] Falha de rede: {ex.Message}"); return new RespostaCerebro("Erro de conexão.", true); }
        catch (Exception ex) { Console.WriteLine($"[GEMINI] Erro inesperado: {ex.Message}"); return new RespostaCerebro("Erro ao falar com o Gemini.", true); }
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
