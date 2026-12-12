using System.Globalization;
using System.Threading.Channels;
using Ezio.Contratos;
using EzioHost.Servicos;

namespace EzioHost.Voz;

/// <summary>
/// Modo conversa: ouvir → pensar → falar → ouvir, como numa ligação, até o Alex se despedir,
/// ficar em silêncio ou algo falhar. Enquanto dura, os comandos de voz ficam pausados.
/// A resposta é falada frase a frase, à medida que chega do cérebro.
/// </summary>
public sealed class SessaoConversa
{
    /// <summary>Quanto esperar o Alex começar a falar antes de encerrar.</summary>
    public static readonly TimeSpan EsperaPorFala = TimeSpan.FromSeconds(20);

    /// <summary>Histórico mantido (falas dos dois); o mais antigo sai primeiro.</summary>
    public const int MaxTurnos = 40;

    private const int MaxFalhasSeguidas = 2;
    /// <summary>Quantas vezes seguidas pedir para repetir antes de desistir.</summary>
    public const int MaxNaoEntendidos = 3;
    private static readonly CultureInfo PtBr = new("pt-BR");

    private readonly ICerebro _cerebro;
    private readonly IEscuta _escuta;
    private readonly IFalante _falante;
    private readonly TimeProvider _relogio;
    private readonly IFerramentas? _ferramentas;
    private readonly Memoria? _memoria;
    private int _ativa;

    /// <param name="ferramentas">Ações que o cérebro pode executar no PC durante a conversa (null: só conversa).</param>
    /// <param name="memoria">Fatos e resumo da conversa anterior que entram no contexto; no fim, guarda o resumo desta.</param>
    public SessaoConversa(ICerebro cerebro, IEscuta escuta, IFalante falante, TimeProvider relogio,
        IFerramentas? ferramentas = null, Memoria? memoria = null)
    {
        _ferramentas = ferramentas;
        _memoria = memoria;
        _cerebro = cerebro;
        _escuta = escuta;
        _falante = falante;
        _relogio = relogio;
    }

    // Ganchos para o rosto e o canal de eventos; não podem lançar nem demorar.
    /// <summary>Frase que o Alex disse na conversa.</summary>
    public Action<string>? AoOuvirFrase { get; set; }
    public Action? AoPensar { get; set; }
    public Action? AoErro { get; set; }

    public bool Ativa => Volatile.Read(ref _ativa) == 1;

    /// <summary>Conduz a conversa inteira; retorna quando ela acaba. Chamar de novo durante uma conversa não faz nada.</summary>
    public async Task ConversarAsync()
    {
        if (Interlocked.Exchange(ref _ativa, 1) == 1) return;
        Console.WriteLine("[CONVERSA] Início.");
        await _escuta.PausarAsync();
        var historico = new List<TurnoConversa>();
        try { await CicloAsync(historico); }
        catch (Exception ex) { Console.WriteLine($"[CONVERSA] Erro inesperado: {ex.Message}"); }
        finally
        {
            await _escuta.RetomarAsync();
            await ResumirAsync(historico);
            Volatile.Write(ref _ativa, 0);
            Console.WriteLine("[CONVERSA] Fim.");
        }
    }

    private async Task CicloAsync(List<TurnoConversa> historico)
    {
        string contexto = MontarContexto();
        int falhasSeguidas = 0, naoEntendidos = 0;

        await _falante.FalarAsync("Pode falar.", TipoFala.Confirmacao);

        while (true)
        {
            var ouvido = await _escuta.OuvirLivreAsync(EsperaPorFala);
            if (ouvido.Desfecho == DesfechoEscuta.NaoEntendido)
            {
                Console.WriteLine("[CONVERSA] Não entendi o que o Alex disse.");
                if (++naoEntendidos >= MaxNaoEntendidos)
                {
                    await _falante.FalarAsync("Não estou conseguindo te entender. Tente de novo daqui a pouco.", TipoFala.Confirmacao);
                    return;
                }
                await _falante.FalarAsync("Não entendi. Pode repetir?", TipoFala.Confirmacao);
                continue;
            }
            naoEntendidos = 0;
            if (ouvido.Desfecho == DesfechoEscuta.Silencio)
            {
                Console.WriteLine("[CONVERSA] Silêncio; encerrando.");
                await _falante.FalarAsync("Vou ficar quieto. Se precisar, é só chamar.", TipoFala.Confirmacao);
                return;
            }
            if (ouvido.Desfecho == DesfechoEscuta.Erro)
            {
                Console.WriteLine($"[CONVERSA] Erro ao ouvir: {ouvido.Erro}");
                Avisar(AoErro);
                await _falante.FalarAsync(ouvido.Erro!, TipoFala.Resposta);
                return;
            }

            string frase = ouvido.Texto!;
            Console.WriteLine($"[CONVERSA] Alex: {frase}");
            Avisar(() => AoOuvirFrase?.Invoke(frase));
            if (Despedida.Eh(frase))
            {
                await _falante.FalarAsync("Até mais, Alex.", TipoFala.Resposta);
                return;
            }

            historico.Add(new TurnoConversa(true, frase));
            Avisar(AoPensar);
            if (await ResponderAsync(historico, contexto))
            {
                falhasSeguidas = 0;
                Aparar(historico);
            }
            else
            {
                historico.RemoveAt(historico.Count - 1); // o histórico precisa alternar Alex e Ezio
                if (++falhasSeguidas >= MaxFalhasSeguidas) return;
            }
        }
    }

    // Fala cada frase assim que ela fica completa, enquanto o resto da resposta ainda chega.
    private async Task<bool> ResponderAsync(List<TurnoConversa> historico, string contexto)
    {
        var frases = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var separador = new SeparadorFrases();
        bool algoFalado = false;

        var falador = Task.Run(async () =>
        {
            await foreach (var f in frases.Reader.ReadAllAsync())
            {
                await _falante.FalarAsync(f, algoFalado ? TipoFala.Continuacao : TipoFala.Resposta);
                algoFalado = true;
            }
        });

        // O áudio de cada frase já começa a ser gerado enquanto a anterior é falada.
        void Enfileirar(string frase)
        {
            _falante.Preparar(frase);
            frases.Writer.TryWrite(frase);
        }

        RespostaCerebro resposta;
        try
        {
            resposta = await _cerebro.ConversarAsync(historico, contexto, trecho =>
            {
                foreach (var f in separador.Acrescentar(trecho)) Enfileirar(f);
            }, _ferramentas);
            // Numa falha no meio do caminho, a frase pela metade fica sem ser dita.
            if (!resposta.Falhou && separador.Finalizar() is { } resto) Enfileirar(resto);
        }
        finally
        {
            frases.Writer.Complete();
            await falador;
        }

        if (resposta.Falhou)
        {
            Avisar(AoErro);
            await _falante.FalarAsync(resposta.Texto, algoFalado ? TipoFala.Continuacao : TipoFala.Resposta);
            return false;
        }

        historico.Add(new TurnoConversa(false, resposta.Texto));
        return true;
    }

    /// <summary>Data e hora, mais o que a memória guarda: fatos sobre o Alex e o resumo da conversa anterior.</summary>
    public string MontarContexto()
    {
        var agora = _relogio.GetLocalNow();
        var sb = new System.Text.StringBuilder($"Hoje é {agora.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr)}, {agora:HH:mm}.");
        if (_memoria == null) return sb.ToString();

        var fatos = _memoria.Fatos();
        if (fatos.Count > 0)
        {
            sb.Append("\n\nO que você sabe sobre o Alex (da sua memória; use com naturalidade, sem recitar):");
            foreach (var f in fatos) sb.Append($"\n- {f}");
        }
        if (_memoria.UltimaConversa() is var (resumo, quando))
            sb.Append($"\n\nResumo da conversa anterior ({quando.ToLocalTime().ToString("dddd, d/MM 'às' HH:mm", PtBr)}): {resumo}");
        return sb.ToString();
    }

    // Um resumo curto da conversa, para a próxima começar sabendo do que se falou.
    private async Task ResumirAsync(List<TurnoConversa> historico)
    {
        if (_memoria == null || !historico.Any(t => !t.DoUsuario)) return;
        try
        {
            var transcricao = string.Join("\n", historico.Select(t => (t.DoUsuario ? "Alex: " : "Ezio: ") + t.Texto));
            var r = await _cerebro.PerguntarAsync(
                "Resuma a conversa abaixo, entre o Alex e você, em no máximo três frases, para você se lembrar dela na próxima conversa. "
                + "Guarde os assuntos, pedidos e pendências; não invente nada. Responda só com o resumo.\n\n" + transcricao);
            if (r.Falhou) return;
            _memoria.GuardarResumo(r.Texto, _relogio.GetLocalNow());
            Console.WriteLine($"[CONVERSA] Resumo guardado: {r.Texto}");
        }
        catch (Exception ex) { Console.WriteLine($"[CONVERSA] Falha ao resumir: {ex.Message}"); }
    }

    // Remove o par (Alex, Ezio) mais antigo: o histórico continua começando por uma fala do Alex.
    private static void Aparar(List<TurnoConversa> historico)
    {
        while (historico.Count > MaxTurnos) historico.RemoveRange(0, 2);
    }

    private static void Avisar(Action? gancho)
    {
        try { gancho?.Invoke(); }
        catch (Exception ex) { Console.WriteLine($"[CONVERSA] Falha ao publicar evento: {ex.Message}"); }
    }
}

/// <summary>Reconhece quando o Alex quer encerrar a conversa ("tchau Ezio", "pode parar"...).</summary>
public static class Despedida
{
    private static readonly string[] Expressoes =
    [
        "tchau", "até mais", "até logo", "pode parar", "pode encerrar", "é só isso", "era só isso",
        "encerrar conversa", "encerrar a conversa", "encerra a conversa", "fim da conversa", "sair da conversa",
    ];

    // Uma frase longa que só menciona "tchau" ("como se diz tchau em inglês?") não encerra.
    private const int MaxPalavras = 6;

    public static bool Eh(string frase)
    {
        var palavras = new string(frase.ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (palavras.Length == 0 || palavras.Length > MaxPalavras) return false;
        string normalizada = $" {string.Join(' ', palavras)} ";
        return Expressoes.Any(e => normalizada.Contains($" {e} "));
    }
}
