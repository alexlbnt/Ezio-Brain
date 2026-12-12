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
    private static readonly CultureInfo PtBr = new("pt-BR");

    private readonly ICerebro _cerebro;
    private readonly IEscuta _escuta;
    private readonly IFalante _falante;
    private readonly TimeProvider _relogio;
    private readonly IFerramentas? _ferramentas;
    private int _ativa;

    /// <param name="ferramentas">Ações que o cérebro pode executar no PC durante a conversa (null: só conversa).</param>
    public SessaoConversa(ICerebro cerebro, IEscuta escuta, IFalante falante, TimeProvider relogio, IFerramentas? ferramentas = null)
    {
        _ferramentas = ferramentas;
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
        try { await CicloAsync(); }
        catch (Exception ex) { Console.WriteLine($"[CONVERSA] Erro inesperado: {ex.Message}"); }
        finally
        {
            await _escuta.RetomarAsync();
            Volatile.Write(ref _ativa, 0);
            Console.WriteLine("[CONVERSA] Fim.");
        }
    }

    private async Task CicloAsync()
    {
        var agora = _relogio.GetLocalNow();
        string contexto = $"Hoje é {agora.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr)}, {agora:HH:mm}.";
        var historico = new List<TurnoConversa>();
        int falhasSeguidas = 0;

        await _falante.FalarAsync("Pode falar.", TipoFala.Confirmacao);

        while (true)
        {
            var ouvido = await _escuta.OuvirLivreAsync(EsperaPorFala);
            if (ouvido.Desfecho == DesfechoEscuta.Silencio)
            {
                await _falante.FalarAsync("Vou ficar quieto. Se precisar, é só chamar.", TipoFala.Confirmacao);
                return;
            }
            if (ouvido.Desfecho == DesfechoEscuta.Erro)
            {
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
