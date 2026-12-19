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
    private readonly Func<string>? _contextoDoDia;
    private int _ativa;

    /// <param name="ferramentas">Ações que o cérebro pode executar no PC durante a conversa (null: só conversa).</param>
    /// <param name="memoria">Fatos e resumo da conversa anterior que entram no contexto; no fim, guarda o resumo desta.</param>
    /// <param name="contextoDoDia">Agenda e tarefas de hoje, já em texto; precisa responder na hora.</param>
    public SessaoConversa(ICerebro cerebro, IEscuta escuta, IFalante falante, TimeProvider relogio,
        IFerramentas? ferramentas = null, Memoria? memoria = null, Func<string>? contextoDoDia = null)
    {
        _ferramentas = ferramentas;
        _memoria = memoria;
        _contextoDoDia = contextoDoDia;
        _cerebro = cerebro;
        _escuta = escuta;
        _falante = falante;
        _relogio = relogio;
    }

    // Ganchos para o rosto e o canal de eventos; não podem lançar nem demorar.
    /// <summary>Frase que o Alex disse na conversa.</summary>
    public Action<string>? AoOuvirFrase { get; set; }
    public Action? AoPensar { get; set; }

    /// <summary>Emoção da resposta, vinda da etiqueta do Claude (null: neutra).</summary>
    public Action<Humor?>? AoSentir { get; set; }
    public Action? AoErro { get; set; }

    /// <summary>Resposta dada com sucesso, completa.</summary>
    public Action<string>? AoResponder { get; set; }

    public bool Ativa => Volatile.Read(ref _ativa) == 1;

    /// <summary>Depois de responder a quem chamou pelo nome, quanto esperar a próxima fala sem precisar do nome.</summary>
    public static readonly TimeSpan JanelaContinuacao = TimeSpan.FromSeconds(8);

    /// <summary>Quando a resposta termina numa pergunta, o Alex precisa de um tempo para pensar.</summary>
    public static readonly TimeSpan JanelaDepoisDePergunta = TimeSpan.FromSeconds(15);

    /// <summary>"Ezio, vamos conversar": conversa longa, até a despedida ou 20 s de silêncio.</summary>
    public Task ConversarAsync() => ConduzirAsync(false, null, null);

    /// <summary>
    /// "Ezio" ou "Ezio, ...": responde o pedido (gravado, se veio junto) e segue ouvindo por uma janela curta.
    /// </summary>
    /// <param name="pedidoGravado">Áudio do chamado, ainda por transcrever.</param>
    /// <param name="pedidoTranscrito">Pedido já em texto e sem o nome, quando o chamado precisou ser conferido.</param>
    public Task ConversarPeloNomeAsync(byte[]? pedidoGravado, string? pedidoTranscrito = null) => ConduzirAsync(true, pedidoGravado, pedidoTranscrito);

    /// <summary>Conduz a conversa inteira; retorna quando ela acaba. Chamar de novo durante uma conversa não faz nada.</summary>
    private async Task ConduzirAsync(bool peloNome, byte[]? pedidoGravado, string? pedidoTranscrito)
    {
        if (Interlocked.Exchange(ref _ativa, 1) == 1) return;
        Console.WriteLine("[CONVERSA] Início.");
        await _escuta.PausarAsync();
        var historico = new List<TurnoConversa>();
        try { await CicloAsync(historico, peloNome, pedidoGravado, pedidoTranscrito); }
        catch (Exception ex) { Console.WriteLine($"[CONVERSA] Erro inesperado: {ex.Message}"); }
        finally
        {
            await _escuta.RetomarAsync();
            await ResumirAsync(historico);
            Volatile.Write(ref _ativa, 0);
            Console.WriteLine("[CONVERSA] Fim.");
        }
    }

    private async Task CicloAsync(List<TurnoConversa> historico, bool peloNome, byte[]? pedidoGravado, string? pedidoTranscrito)
    {
        string contexto = MontarContexto();
        int falhasSeguidas = 0, naoEntendidos = 0;
        // Pelo nome, a conversa é leve: um bipe no lugar do "Pode falar" e uma janela curta depois de cada resposta.
        var espera = peloNome ? JanelaContinuacao : EsperaPorFala;

        ResultadoEscuta? proximo = null;
        if (!string.IsNullOrWhiteSpace(pedidoTranscrito)) proximo = ResultadoEscuta.DeFrase(pedidoTranscrito);
        else if (peloNome && pedidoGravado is { Length: > 0 })
        {
            var transcrito = await _escuta.TranscreverAsync(pedidoGravado);
            if (transcrito.Desfecho == DesfechoEscuta.Frase && Chamado.SemONome(transcrito.Texto!) is { Length: > 0 } pedido)
                proximo = ResultadoEscuta.DeFrase(pedido);
        }
        if (proximo == null)
        {
            if (peloNome)
            {
                Console.WriteLine("[CONVERSA] Bipe; esperando o pedido.");
                await _falante.BiparAsync();
            }
            else await _falante.FalarAsync("Pode falar.", TipoFala.Confirmacao);
        }

        while (true)
        {
            var ouvido = proximo ?? await _escuta.OuvirLivreAsync(
                peloNome && historico.Count > 0 && historico[^1].Texto.TrimEnd().EndsWith('?') ? JanelaDepoisDePergunta : espera);
            proximo = null;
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
                if (!peloNome) await _falante.FalarAsync("Vou ficar quieto. Se precisar, é só chamar.", TipoFala.Confirmacao);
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

            // Só o nome, no meio da conversa: ele está chamando, o pedido vem em seguida.
            if (Chamado.SemONome(frase).Length == 0)
            {
                Console.WriteLine("[CONVERSA] Bipe; esperando o pedido.");
                await _falante.BiparAsync();
                continue;
            }

            historico.Add(new TurnoConversa(true, frase));
            _ferramentas?.AoNovaFala();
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
        // Latência percebida: do fim da fala do Alex até o Ezio começar a responder.
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        long primeiraPalavraMs = -1, comecouAFalarMs = -1;

        var falador = Task.Run(async () =>
        {
            await foreach (var f in frases.Reader.ReadAllAsync())
            {
                if (comecouAFalarMs < 0) comecouAFalarMs = cronometro.ElapsedMilliseconds;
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

        // As etiquetas de emoção mudam o rosto e não são faladas.
        var filtro = new FiltroEmocao(emocao => Avisar(() => AoSentir?.Invoke(emocao)));
        RespostaCerebro resposta;
        try
        {
            resposta = await _cerebro.ConversarAsync(historico, contexto, trecho =>
            {
                if (primeiraPalavraMs < 0) primeiraPalavraMs = cronometro.ElapsedMilliseconds;
                foreach (var f in separador.Acrescentar(filtro.Filtrar(trecho))) Enfileirar(f);
            }, _ferramentas);
            // Numa falha no meio do caminho, a frase pela metade fica sem ser dita.
            if (!resposta.Falhou)
            {
                foreach (var f in separador.Acrescentar(filtro.Finalizar())) Enfileirar(f);
                if (separador.Finalizar() is { } resto) Enfileirar(resto);
            }
        }
        finally
        {
            frases.Writer.Complete();
            await falador;
            Console.WriteLine($"[CONVERSA] Latência: primeira palavra em {primeiraPalavraMs} ms, começou a falar em {comecouAFalarMs} ms.");
        }

        if (resposta.Falhou)
        {
            Avisar(AoErro);
            await _falante.FalarAsync(FiltroEmocao.Limpar(resposta.Texto), algoFalado ? TipoFala.Continuacao : TipoFala.Resposta);
            return false;
        }

        historico.Add(new TurnoConversa(false, resposta.Texto, resposta.Acoes));
        Avisar(() => AoResponder?.Invoke(resposta.Texto));
        return true;
    }

    /// <summary>Data e hora, mais o que a memória guarda: fatos sobre o Alex e o resumo da conversa anterior.</summary>
    public string MontarContexto()
    {
        var agora = _relogio.GetLocalNow();
        var sb = new System.Text.StringBuilder($"Hoje é {agora.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr)}, {agora:HH:mm}.");
        if (_contextoDoDia?.Invoke() is { Length: > 0 } dia) sb.Append("\n\n").Append(dia);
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

/// <summary>Tira o "Ezio" do começo do pedido transcrito (o Azure escreve "Ezio", "Ézio", "Ecio"...).</summary>
public static class Continuacao
{
    /// <summary>
    /// Espera a fala continuar. Devolve false se nada foi dito durante <paramref name="pausa"/>; true quando
    /// houve fala e ela terminou (ou passou de <paramref name="maximo"/>).
    /// </summary>
    public static async Task<bool> EsperarAsync(Func<bool> falando, TimeSpan pausa, TimeSpan maximo)
    {
        var total = System.Diagnostics.Stopwatch.StartNew();
        while (!falando())
        {
            if (total.Elapsed >= pausa) return false;
            await Task.Delay(40);
        }
        while (falando() && total.Elapsed < maximo) await Task.Delay(40);
        return true;
    }
}

public static class Chamado
{
    private static readonly System.Text.RegularExpressions.Regex Nome =
        new(@"^\W*(h?[eé][szcç]{1,2}i[oô]|d[eé]cimo|r[eé]gio|é\s+cio)\b[\s,.!?:;-]*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex NomeTorto =
        new(@"^\W*[a-zà-ú]{1,4}[eéê][szxcç]{1,2}i[oô]\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Confere um chamado de que o Windows não teve certeza, a partir da transcrição do Azure.
    /// Devolve null se não era com o Ezio; senão, o comando fixo dito ou o pedido livre (vazio: só o nome).
    /// </summary>
    public static (string? Comando, string Pedido)? Conferir(string? transcricao)
    {
        if (string.IsNullOrWhiteSpace(transcricao)) return null;
        bool comecaComONome = Nome.IsMatch(transcricao.Trim());
        string pedido = SemONome(transcricao);
        string frase = Simplificar(comecaComONome ? "ezio " + pedido : transcricao);
        if (FrasesVoz.Comandos.TryGetValue(frase, out var comando)) return (comando, pedido);
        return comecaComONome ? (null, pedido) : null;
    }

    /// <summary>
    /// Como <see cref="Conferir"/>, mas se o Windows ouviu só o nome o chamado vale mesmo sem confirmação.
    /// O que foi dito sem o nome confirmado não vira pedido: o Ezio só bipa e escuta.
    /// Um nome torto do Azure ("Flexio", "Presio") conta como confirmação, porque o Windows também ouviu "Ezio".
    /// </summary>
    public static (string? Comando, string Pedido)? Resolver(bool ouviuSoONome, string? transcricao) =>
        Conferir(transcricao)
        ?? (ouviuSoONome ? Conferir(NomeTorto.Replace(transcricao?.Trim() ?? "", "Ezio", 1)) ?? (null, "") : null);

    // Como nas frases fixas: minúsculas, sem pontuação e com "ezio" sem acento.
    private static string Simplificar(string texto)
    {
        var limpo = new string(texto.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
        return string.Join(' ', limpo.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p == "ézio" ? "ezio" : p));
    }

    public static string SemONome(string texto)
    {
        string resto = Nome.Replace(texto.Trim(), "", 1).Trim();
        return resto.Length > 0 ? char.ToUpper(resto[0]) + resto[1..] : "";
    }
}
