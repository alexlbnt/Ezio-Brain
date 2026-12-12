using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace EzioHost.Servicos;

/// <summary>Cérebro principal do Ezio: Claude pela API da Anthropic (SDK oficial).</summary>
public sealed class CerebroClaude : ICerebro
{
    public const string ModeloPadrao = "claude-haiku-5-5";

    // Fixo (sem hora nem dados variáveis) para poder ser reaproveitado em cache quando crescer.
    private const string PromptSistema = """
        Você é o Ezio, o assistente pessoal do Alex, que roda no computador dele em Goiânia.
        Sua resposta será FALADA por um sintetizador de voz, então:
        - Responda em português do Brasil, como uma pessoa real conversando, não como um robô.
        - Use frases curtas. Por padrão, no máximo duas ou três frases, a menos que o Alex peça detalhes.
        - Nunca use markdown, asteriscos, listas, títulos, emojis ou links.
        - Escreva números e siglas de um jeito que soe natural em voz alta.
        Personalidade: estilo JARVIS, prestativo, confiante e levemente sarcástico, sem exagero.
        """;

    private readonly AnthropicClient? _cliente;
    private readonly string _modelo;

    public CerebroClaude(HttpClient http, string? apiKey, string? modelo = null)
    {
        _modelo = string.IsNullOrWhiteSpace(modelo) ? ModeloPadrao : modelo;
        if (!string.IsNullOrWhiteSpace(apiKey))
            // BaseUrl fixa: o SDK leria ANTHROPIC_BASE_URL do ambiente (ferramentas de dev às vezes a definem).
            _cliente = new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 1, BaseUrl = "https://api.anthropic.com" };
    }

    public string Nome => "Claude";
    public bool Configurado => _cliente != null;

    public async Task<RespostaCerebro> PerguntarAsync(string prompt)
    {
        if (_cliente == null)
        {
            Console.WriteLine("[CLAUDE] Chave não configurada.");
            return new RespostaCerebro("Minha chave do Claude não está configurada.", true);
        }
        try
        {
            var resposta = await _cliente.Messages.Create(new MessageCreateParams
            {
                Model = _modelo,
                MaxTokens = 2048,
                System = PromptSistema,
                // Voz pede resposta rápida: pensar pouco.
                OutputConfig = new OutputConfig { Effort = Effort.Low },
                Messages = [new UserMessageParam { Content = prompt }],
            });

            if (resposta.StopReason == "refusal")
            {
                Console.WriteLine($"[CLAUDE] Recusou responder ({resposta.StopDetails?.Category}).");
                return new RespostaCerebro("Prefiro não responder isso.", true);
            }

            string texto = string.Concat(resposta.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
            if (texto.Length == 0)
            {
                Console.WriteLine($"[CLAUDE] Resposta sem texto (stop_reason={resposta.StopReason}).");
                return new RespostaCerebro("Não consegui formular uma resposta.", true);
            }

            Console.WriteLine($"[CLAUDE] OK ({_modelo}): {texto}");
            return new RespostaCerebro(texto, false);
        }
        catch (AnthropicUnauthorizedException) { Console.WriteLine("[CLAUDE] Chave inválida (401)."); return new RespostaCerebro("Minha chave do Claude é inválida.", true); }
        catch (AnthropicRateLimitException) { Console.WriteLine("[CLAUDE] Limite de uso (429)."); return new RespostaCerebro("Estou processando muita informação. Aguarde.", true); }
        catch (AnthropicServiceException ex) { Console.WriteLine($"[CLAUDE] Erro da API: {ex.Message}"); return new RespostaCerebro("O Claude retornou um erro.", true); }
        catch (TaskCanceledException) { Console.WriteLine("[CLAUDE] Tempo esgotado."); return new RespostaCerebro("O Claude demorou demais para responder.", true); }
        catch (Exception ex) { Console.WriteLine($"[CLAUDE] Falha: {ex.Message}"); return new RespostaCerebro("Erro ao falar com o Claude.", true); }
    }
}
