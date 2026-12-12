using System.Text;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace EzioHost.Servicos;

/// <summary>Cérebro principal do Ezio: Claude pela API da Anthropic (SDK oficial).</summary>
public sealed class CerebroClaude : ICerebro
{
    public const string ModeloPadrao = "claude-haiku-5-5";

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

    public Task<RespostaCerebro> PerguntarAsync(string prompt) =>
        PedirAsync(PersonalidadeEzio.Base, [new UserMessageParam { Content = prompt }], null);

    public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho)
    {
        List<MessageParam> mensagens = historico
            .Select(t => t.DoUsuario
                ? (MessageParam)new UserMessageParam { Content = t.Texto }
                : new AssistantMessageParam { Content = t.Texto })
            .ToList();
        return PedirAsync(PersonalidadeEzio.ParaConversa(contexto), mensagens, aoTrecho);
    }

    // Sempre em streaming: a conversa fala as frases à medida que chegam; a pergunta avulsa só junta tudo.
    private async Task<RespostaCerebro> PedirAsync(string sistema, List<MessageParam> mensagens, Action<string>? aoTrecho)
    {
        if (_cliente == null)
        {
            Console.WriteLine("[CLAUDE] Chave não configurada.");
            return new RespostaCerebro("Minha chave do Claude não está configurada.", true);
        }
        try
        {
            var parametros = new MessageCreateParams
            {
                Model = _modelo,
                MaxTokens = 2048,
                System = sistema,
                // Voz pede resposta rápida: pensar pouco.
                OutputConfig = new OutputConfig { Effort = Effort.Low },
                Messages = mensagens,
            };

            var texto = new StringBuilder();
            string? motivoFim = null;
            await foreach (RawMessageStreamEvent evento in _cliente.Messages.CreateStreaming(parametros))
            {
                if (evento.TryPickContentBlockDelta(out var bloco) && bloco.Delta.TryPickText(out var trecho))
                {
                    texto.Append(trecho.Text);
                    aoTrecho?.Invoke(trecho.Text);
                }
                else if (evento.TryPickDelta(out var fim) && fim.Delta.StopReason is { } motivo)
                {
                    motivoFim = motivo.Raw();
                }
            }

            if (motivoFim == "refusal")
            {
                Console.WriteLine("[CLAUDE] Recusou responder.");
                return new RespostaCerebro("Prefiro não responder isso.", true);
            }

            string resposta = texto.ToString().Trim();
            if (resposta.Length == 0)
            {
                Console.WriteLine($"[CLAUDE] Resposta sem texto (stop_reason={motivoFim}).");
                return new RespostaCerebro("Não consegui formular uma resposta.", true);
            }

            Console.WriteLine($"[CLAUDE] OK ({_modelo}): {resposta}");
            return new RespostaCerebro(resposta, false);
        }
        catch (AnthropicUnauthorizedException) { Console.WriteLine("[CLAUDE] Chave inválida (401)."); return new RespostaCerebro("Minha chave do Claude é inválida.", true); }
        catch (AnthropicRateLimitException) { Console.WriteLine("[CLAUDE] Limite de uso (429)."); return new RespostaCerebro("Estou processando muita informação. Aguarde.", true); }
        catch (AnthropicServiceException ex) { Console.WriteLine($"[CLAUDE] Erro da API: {ex.Message}"); return new RespostaCerebro("O Claude retornou um erro.", true); }
        catch (TaskCanceledException) { Console.WriteLine("[CLAUDE] Tempo esgotado."); return new RespostaCerebro("O Claude demorou demais para responder.", true); }
        catch (Exception ex) { Console.WriteLine($"[CLAUDE] Falha: {ex.Message}"); return new RespostaCerebro("Erro ao falar com o Claude.", true); }
    }
}
