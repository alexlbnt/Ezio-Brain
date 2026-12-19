using System.Text;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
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

    public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
    {
        // As ações de uma resposta vão como registro no começo da fala seguinte do Alex: assim o Claude sabe o que já
        // fez sem ver o registro como texto dele (e sem passar a imitá-lo nas respostas faladas).
        var mensagens = new List<MessageParam>();
        IReadOnlyList<string>? acoesAnteriores = null;
        foreach (var t in historico)
        {
            if (t.DoUsuario)
            {
                string texto = acoesAnteriores is { Count: > 0 }
                    ? $"[Registro do sistema: na resposta anterior você usou as ferramentas: {string.Join("; ", acoesAnteriores)}]\n{t.Texto}"
                    : t.Texto;
                mensagens.Add(new UserMessageParam { Content = texto });
            }
            else
            {
                mensagens.Add(new AssistantMessageParam { Content = t.Texto });
                acoesAnteriores = t.Acoes;
            }
        }
        if (mensagens.Count > 0 && historico[^1].DoUsuario && ferramentas?.Situacao() is { } situacao)
        {
            string registro = acoesAnteriores is { Count: > 0 }
                ? $"na resposta anterior você usou as ferramentas: {string.Join("; ", acoesAnteriores)}. " : "";
            mensagens[^1] = new UserMessageParam { Content = $"[Registro do sistema: {registro}{situacao}]\n{historico[^1].Texto}" };
        }
        return PedirAsync(PersonalidadeEzio.ParaConversa(contexto, ferramentas != null), mensagens, aoTrecho, ferramentas);
    }

    /// <summary>Quantas vezes o Claude pode usar ferramentas numa mesma resposta.</summary>
    public const int MaxVoltasComFerramentas = 5;

    // Sempre em streaming: a conversa fala as frases à medida que chegam; a pergunta avulsa só junta tudo.
    // Com ferramentas, repete: o Claude pede ações, o Ezio executa e devolve os resultados, até ele terminar de responder.
    private async Task<RespostaCerebro> PedirAsync(string sistema, List<MessageParam> mensagens, Action<string>? aoTrecho, IFerramentas? ferramentas = null)
    {
        if (_cliente == null)
        {
            Console.WriteLine("[CLAUDE] Chave não configurada.");
            return new RespostaCerebro("Minha chave do Claude não está configurada.", true);
        }
        try
        {
            List<ToolUnion>? ferramentasApi = ferramentas?.Definicoes
                .Select(d => (ToolUnion)new Tool
                {
                    Name = d.Nome,
                    Description = d.Descricao,
                    InputSchema = new()
                    {
                        Properties = d.Propriedades.ToDictionary(p => p.Key, p => p.Value),
                        Required = d.Obrigatorias.ToList(),
                    },
                })
                .ToList();

            var texto = new StringBuilder();
            var acoes = new List<string>();
            for (int volta = 1; ; volta++)
            {
                var parametros = new MessageCreateParams
                {
                    Model = _modelo,
                    MaxTokens = 2048,
                    System = sistema,
                    // Voz pede resposta rápida: pensar pouco.
                    OutputConfig = new OutputConfig { Effort = Effort.Low },
                    // Cache de prompt: personalidade, ferramentas e o começo da conversa não são reprocessados a cada fala.
                    CacheControl = new CacheControlEphemeral(),
                    Messages = mensagens,
                };
                if (ferramentasApi != null) parametros = parametros with { Tools = ferramentasApi };

                // O agregador monta a mensagem completa (com pensamento e pedidos de ferramenta intactos)
                // enquanto o texto já vai sendo repassado para ser falado.
                var agregador = new MessageContentAggregator();
                await foreach (RawMessageStreamEvent evento in _cliente.Messages.CreateStreaming(parametros).CollectAsync(agregador))
                {
                    if (evento.TryPickContentBlockDelta(out var bloco) && bloco.Delta.TryPickText(out var trecho))
                    {
                        texto.Append(trecho.Text);
                        aoTrecho?.Invoke(trecho.Text);
                    }
                }
                Message mensagem = agregador.Message();
                string? motivoFim = mensagem.StopReason?.Raw();

                if (motivoFim == "refusal")
                {
                    Console.WriteLine("[CLAUDE] Recusou responder.");
                    return new RespostaCerebro("Prefiro não responder isso.", true);
                }

                var pedidos = mensagem.Content.Select(b => b.TryPickToolUse(out var uso) ? uso : null).OfType<ToolUseBlock>().ToList();
                if (motivoFim != "tool_use" || ferramentas == null || pedidos.Count == 0) break;
                if (volta >= MaxVoltasComFerramentas)
                {
                    Console.WriteLine("[CLAUDE] Ferramentas demais numa resposta; parando.");
                    break;
                }

                // Termina a frase dita antes da ação ("Vou ver...") para ela ser falada já.
                if (texto.Length > 0 && !char.IsWhiteSpace(texto[^1]))
                {
                    texto.Append(' ');
                    aoTrecho?.Invoke("\n");
                }

                mensagens.Add(new AssistantMessageParam { Content = mensagem.Content.Select(b => new ContentBlockParam(b.Json)).ToList() });
                var resultados = new List<ContentBlockParam>();
                foreach (var uso in pedidos)
                {
                    var resultado = await ferramentas.ExecutarAsync(uso.Name, uso.Input);
                    acoes.Add($"{uso.Name}: {resultado.Texto}");
                    Console.WriteLine($"[CLAUDE] Ferramenta {uso.Name}: {resultado.Texto}");
                    resultados.Add(new ToolResultBlockParam { ToolUseID = uso.ID, Content = resultado.Texto, IsError = resultado.Erro });
                }
                mensagens.Add(new UserMessageParam { Content = resultados });
            }

            string resposta = texto.ToString().Trim();
            if (resposta.Length == 0)
            {
                Console.WriteLine("[CLAUDE] Resposta sem texto.");
                return new RespostaCerebro("Não consegui formular uma resposta.", true);
            }

            Console.WriteLine($"[CLAUDE] OK ({_modelo}): {resposta}");
            return new RespostaCerebro(resposta, false, acoes.Count > 0 ? acoes : null);
        }
        catch (AnthropicUnauthorizedException) { Console.WriteLine("[CLAUDE] Chave inválida (401)."); return new RespostaCerebro("Minha chave do Claude é inválida.", true); }
        catch (AnthropicRateLimitException) { Console.WriteLine("[CLAUDE] Limite de uso (429)."); return new RespostaCerebro("Estou processando muita informação. Aguarde.", true); }
        catch (AnthropicServiceException ex) { Console.WriteLine($"[CLAUDE] Erro da API: {ex.Message}"); return new RespostaCerebro("O Claude retornou um erro.", true); }
        catch (TaskCanceledException) { Console.WriteLine("[CLAUDE] Tempo esgotado."); return new RespostaCerebro("O Claude demorou demais para responder.", true); }
        catch (Exception ex) { Console.WriteLine($"[CLAUDE] Falha: {ex.Message}"); return new RespostaCerebro("Erro ao falar com o Claude.", true); }
    }
}
