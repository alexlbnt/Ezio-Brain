using Ezio.Contratos;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;

namespace EzioHost.Voz;

/// <summary>
/// Escuta contínua dos comandos com o reconhecedor de fala do Windows (WinRT), que funciona
/// offline em pt-BR. O ditado das anotações exige o "Reconhecimento de fala online" ligado
/// em Configurações > Privacidade e segurança > Fala.
/// </summary>
public sealed class Ouvido : IEscuta
{
    private const uint HRESULT_PRIVACIDADE_FALA_RECUSADA = 0x80045509;
    private const uint HRESULT_SEM_MICROFONE = 0xC00DABE0;

    private readonly bool _debug = Environment.GetEnvironmentVariable("EZIO_DEBUG_VOZ") == "1";

    private SpeechRecognizer? _reconhecedor; // mantido como campo para não ser coletado pelo GC
    private Func<string, Task>? _aoComando;
    private volatile bool _mudo;             // silenciado pelo Alex: nada de ouvir até ele religar
    private volatile bool _pausado;          // true enquanto o Ezio fala ou o ditado usa o microfone
    private int _pausas;                     // pausas pedidas e ainda não retomadas (fala e ditado se sobrepõem)
    private readonly SemaphoreSlim _trava = new(1, 1); // serializa parar/iniciar a sessão
    private SpeechRecognizerState _estado = SpeechRecognizerState.Idle;
    private DateTime _ultimaMudanca = DateTime.Now;
    private bool _reconstruirAoRetomar;      // a escuta pediu para ser recriada durante uma pausa

    // Ganchos de publicação (rosto e canal de eventos). Rodam na thread do reconhecedor:
    // são baratos e nunca lançam (ver Avisar), para não atrapalhar a escuta.
    /// <summary>Frase reconhecida e o comando interno correspondente.</summary>
    public Action<string, string>? AoReconhecer { get; set; }
    /// <summary>true quando o reconhecedor detecta fala; false ao sair desse estado.</summary>
    public Action<bool>? AoOuvir { get; set; }
    /// <summary>Chamado antes de falar uma mensagem de erro do ditado.</summary>
    public Action? AoErro { get; set; }
    /// <summary>
    /// Chamado pelo nome: "Ezio" sozinho (áudio null) ou "Ezio, ..." com um pedido, cujo áudio gravado
    /// vem junto para ser transcrito. Roda na thread do reconhecedor: quem recebe não pode demorar.
    /// </summary>
    /// <remarks>O segundo valor é o pedido já transcrito, quando o chamado foi conferido antes.</remarks>
    public Action<byte[]?, string?>? AoChamar { get; set; }

    // Chamados em que o Windows não teve certeza são conferidos no Azure, um de cada vez.
    // O limite por minuto evita enviar (e pagar) a TV ou uma conversa ao fundo sem parar.
    private const int MaxConferenciasPorMinuto = 10;
    private readonly SemaphoreSlim _conferencia = new(1, 1);
    private readonly Queue<DateTime> _conferencias = new();
    /// <summary>Depois do nome, quanto esperar o pedido começar ("Ezio... que horas são?").</summary>
    private static readonly TimeSpan PausaDepoisDoNome = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxPedido = TimeSpan.FromSeconds(12);

    // Os últimos 30 s do microfone, para recortar o pedido que veio colado no "Ezio".
    private readonly BufferAudio _bufferAudio = new(TimeSpan.FromSeconds(30));

    /// <summary>Volume atual do microfone (0 a 100), para os olhos da ilha reagirem à voz.</summary>
    public int NivelVoz() => _bufferAudio.Nivel(TimeSpan.FromMilliseconds(100));
    private GravadorMicrofone? _gravador;

    /// <summary>"Ezio" dito sozinho dura menos que isso; mais longo, veio um pedido junto.</summary>
    private static readonly TimeSpan DuracaoSoONome = TimeSpan.FromSeconds(1.2);

    /// <summary>Reconhecedor preferido para a fala livre (ex.: Azure); sem ele, ou quando falha, usa o ditado do Windows.</summary>
    public IReconhecedorLivre? ReconhecedorLivre { get; set; }

    /// <summary>Sem nenhum sinal do microfone por esse tempo, a escuta é recriada (pode ter ficado surda).</summary>
    private static readonly TimeSpan RevisaoPreventiva = TimeSpan.FromSeconds(90);

    /// <summary>Começa a ouvir. <paramref name="aoComando"/> recebe o comando interno (ex.: "acordar").</summary>
    public async Task IniciarAsync(Func<string, Task> aoComando)
    {
        _aoComando = aoComando;
        try
        {
            var rec = await CriarReconhecedorAsync();
            if (rec == null) return;
            _reconhecedor = rec;
            await rec.ContinuousRecognitionSession.StartAsync();
            _ultimaMudanca = DateTime.Now;
            _gravador = new GravadorMicrofone(_bufferAudio);
            _gravador.Iniciar();

            // Microfone padrão trocado (fone conectado, outro app assumiu o áudio): o reconhecedor
            // continua preso ao antigo e fica surdo sem avisar.
            Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged += (_, _) =>
            {
                if (!_mudo) _gravador?.Iniciar();
                _ = ReconstruirAsync("o microfone padrão mudou");
            };
            _ = Task.Run(VigiarAsync);

            Console.WriteLine("===========================================");
            Console.WriteLine("                EZIO ONLINE                ");
            Console.WriteLine("             Diga: 'Ezio acordar'          ");
            Console.WriteLine("===========================================");
        }
        catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: {DescreverErro(ex)}"); }
    }

    // Um reconhecedor novo, com os comandos e os eventos ligados. Eventos de um reconhecedor já
    // substituído são ignorados (o "sender" deixa de ser o atual).
    private async Task<SpeechRecognizer?> CriarReconhecedorAsync()
    {
        var rec = new SpeechRecognizer(new Language("pt-BR"));
        // Gramática: as frases fixas, "ezio" sozinho e "ezio" seguido de qualquer coisa (GARBAGE).
        var arquivo = await Windows.Storage.StorageFile.GetFileFromPathAsync(GramaticaComandos.Gravar());
        rec.Constraints.Add(new SpeechRecognitionGrammarFileConstraint(arquivo, "comandos"));

        var compilacao = await rec.CompileConstraintsAsync();
        if (compilacao.Status != SpeechRecognitionResultStatus.Success)
        {
            Console.WriteLine($"ERRO CRÍTICO: não consegui preparar os comandos de voz ({compilacao.Status}).");
            rec.Dispose();
            return null;
        }

        // Sem isso a sessão contínua encerra sozinha após um período de silêncio.
        rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);

        // Com ruído ambiente o reconhecedor pode nunca detectar o fim da fala e ficar preso.
        // Os tempos ficam no padrão (encurtá-los cortava as frases); o vigia resolve o travamento.
        rec.StateChanged += (s, e) =>
        {
            if (s != _reconhecedor) return;
            _estado = e.State;
            _ultimaMudanca = DateTime.Now;
            Avisar(() => AoOuvir?.Invoke(e.State == SpeechRecognizerState.SpeechDetected));
            if (_debug) Console.WriteLine($"[VOZ] Estado: {e.State}");
        };

        // Diagnóstico: defina EZIO_DEBUG_VOZ=1 para ver o que o reconhecedor está captando.
        if (_debug)
            rec.HypothesisGenerated += (s, e) => Console.WriteLine($"[VOZ] Ouvindo: '{e.Hypothesis.Text}'");

        rec.ContinuousRecognitionSession.ResultGenerated += async (s, e) =>
        {
            _ultimaMudanca = DateTime.Now;
            try { await TratarResultadoAsync(e.Result); }
            catch (Exception ex) { Console.WriteLine($"[EZIO] Erro ao executar comando: {ex.Message}"); }
        };

        rec.ContinuousRecognitionSession.Completed += async (s, e) =>
        {
            if (rec != _reconhecedor) return;     // reconhecedor antigo, já substituído
            if (_pausado) return;                 // parada intencional (fala ou ditado); quem pausou retoma
            Console.WriteLine($"[EZIO] Escuta encerrada ({e.Status}). Reiniciando...");
            await Task.Delay(1000);
            // Encerrada por si só (microfone tomado, erro de áudio): recria do zero, reiniciar o mesmo não basta.
            await ReconstruirAsync($"a escuta encerrou ({e.Status})");
        };
        return rec;
    }

    /// <summary>
    /// Troca o reconhecedor por um novo e volta a ouvir. Durante uma pausa, só marca para recriar na retomada.
    /// </summary>
    private async Task ReconstruirAsync(string motivo, bool registrar = true)
    {
        await _trava.WaitAsync();
        try
        {
            if (_pausado) { _reconstruirAoRetomar = true; return; }
            await ReconstruirComTravaAsync(motivo, registrar);
        }
        finally { _trava.Release(); }
    }

    // Chamar com _trava já obtida e sem pausa.
    private async Task ReconstruirComTravaAsync(string motivo, bool registrar)
    {
        if (registrar) Console.WriteLine($"[EZIO] Recriando a escuta: {motivo}.");
        _reconstruirAoRetomar = false;
        var antigo = _reconhecedor;
        try
        {
            var novo = await CriarReconhecedorAsync();
            if (novo == null) return;
            _reconhecedor = novo;
            _estado = SpeechRecognizerState.Idle;
            _ultimaMudanca = DateTime.Now;
            if (antigo != null)
            {
                try { await antigo.ContinuousRecognitionSession.CancelAsync(); } catch { }
                antigo.Dispose();
            }
            await novo.ContinuousRecognitionSession.StartAsync();
        }
        catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: não consegui recriar a escuta: {DescreverErro(ex)}"); }
    }

    /// <summary>
    /// Pausa os comandos, ouve uma frase livre e retoma. Devolve o texto ditado ou null;
    /// quando falha, já avisa o usuário por voz.
    /// </summary>
    public async Task<string?> DitarAsync()
    {
        if (_reconhecedor == null) return null;

        await PausarAsync();
        try
        {
            await Fala.FalarAsync("Pode ditar.");
            var resultado = await OuvirLivreAsync(TimeSpan.FromSeconds(8));
            switch (resultado.Desfecho)
            {
                case DesfechoEscuta.Frase: return resultado.Texto;
                case DesfechoEscuta.Silencio or DesfechoEscuta.NaoEntendido: FalarErro("Não entendi a anotação."); return null;
                default: FalarErro(resultado.Erro!); return null;
            }
        }
        finally
        {
            await RetomarAsync();
        }
    }

    /// <summary>
    /// Ouve uma frase livre (ditado, exige o reconhecimento de fala online). Não pausa os comandos nem fala
    /// nada: quem chama pausa antes e decide o que dizer. <paramref name="silencioInicial"/> é quanto esperar
    /// a pessoa começar a falar.
    /// </summary>
    /// <summary>Transcreve o pedido gravado; sem reconhecedor livre (Azure), não há como.</summary>
    public async Task<ResultadoEscuta> TranscreverAsync(byte[] audio)
    {
        if (audio.Length == 0 || ReconhecedorLivre is not { } preferido) return ResultadoEscuta.NaoEntendido;
        return await preferido.TranscreverAsync(audio) ?? ResultadoEscuta.NaoEntendido;
    }

    public async Task<ResultadoEscuta> OuvirLivreAsync(TimeSpan silencioInicial)
    {
        if (_mudo) return ResultadoEscuta.Silencio;
        var ouvido = await OuvirLivreSemMudoAsync(silencioInicial);
        // Silenciado no meio da escuta: o que veio depois não vale.
        return _mudo ? ResultadoEscuta.Silencio : ouvido;
    }

    /// <summary>O Ezio está falando, conversando ou tomando um ditado (o silêncio pela ilha não conta).</summary>
    public bool Ocupado => _pausado && !_mudo;

    /// <summary>Microfone silenciado pelo Alex (botão da ilha).</summary>
    public bool Mudo => _mudo;

    /// <summary>
    /// Silencia ou religa o microfone: comandos, chamadas pelo nome, conversa e a gravação do pedido.
    /// O silêncio é uma pausa a mais na contagem, então a fala do Ezio não o desfaz.
    /// </summary>
    public async Task DefinirMudoAsync(bool mudo)
    {
        await _trocaMudo.WaitAsync();
        try
        {
            if (mudo == _mudo) return;
            _mudo = mudo;
            Console.WriteLine(mudo ? "[EZIO] Microfone silenciado pela ilha." : "[EZIO] Microfone religado pela ilha.");
            if (mudo)
            {
                await PausarAsync();
                _gravador?.Pausar();
            }
            else
            {
                _gravador?.Iniciar();
                await RetomarAsync();
            }
        }
        finally { _trocaMudo.Release(); }
    }

    private readonly SemaphoreSlim _trocaMudo = new(1, 1);

    private async Task<ResultadoEscuta> OuvirLivreSemMudoAsync(TimeSpan silencioInicial)
    {
        if (ReconhecedorLivre is { } preferido)
        {
            Avisar(() => AoOuvir?.Invoke(true));
            ResultadoEscuta? ouvido;
            try { ouvido = await preferido.OuvirAsync(silencioInicial); }
            finally { Avisar(() => AoOuvir?.Invoke(false)); }
            if (ouvido != null) return ouvido;
            Console.WriteLine($"[EZIO] {preferido.Nome} indisponível; usando o ditado do Windows.");
        }
        return await DitadoWindowsAsync(silencioInicial);
    }

    private async Task<ResultadoEscuta> DitadoWindowsAsync(TimeSpan silencioInicial)
    {
        if (_reconhecedor == null) return ResultadoEscuta.Falha("Meu ouvido não está funcionando.");
        try
        {
            using var ditado = new SpeechRecognizer(new Language("pt-BR"));
            ditado.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "ditado"));
            ditado.Timeouts.InitialSilenceTimeout = silencioInicial;
            ditado.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1.5);

            var compilacao = await ditado.CompileConstraintsAsync();
            if (compilacao.Status != SpeechRecognitionResultStatus.Success)
            {
                Console.WriteLine($"[EZIO] Ditado indisponível ({compilacao.Status}).");
                return ResultadoEscuta.Falha("Não consegui preparar o ditado.");
            }

            if (_debug) ditado.HypothesisGenerated += (s, e) => Console.WriteLine($"[VOZ] Ditado ouvindo: '{e.Hypothesis.Text}'");
            Avisar(() => AoOuvir?.Invoke(true));
            SpeechRecognitionResult resultado;
            try { resultado = await ditado.RecognizeAsync(); }
            finally { Avisar(() => AoOuvir?.Invoke(false)); }
            // Sempre registrado: é o que explica uma conversa que "não entende".
            Console.WriteLine($"[EZIO] Ditado: {resultado.Status}, confiança {resultado.Confidence}, texto '{resultado.Text}'");

            if (resultado.Status == SpeechRecognitionResultStatus.Success)
                return string.IsNullOrWhiteSpace(resultado.Text) ? ResultadoEscuta.NaoEntendido : ResultadoEscuta.DeFrase(resultado.Text.Trim());
            if (resultado.Status == SpeechRecognitionResultStatus.TimeoutExceeded)
                return ResultadoEscuta.Silencio;
            if (resultado.Status == SpeechRecognitionResultStatus.NetworkFailure)
                return ResultadoEscuta.Falha("Estou sem internet para entender o que você diz.");
            return ResultadoEscuta.NaoEntendido; // áudio ruim, fala muito baixa ou embolada
        }
        catch (Exception ex) when ((uint)ex.HResult == HRESULT_PRIVACIDADE_FALA_RECUSADA)
        {
            Console.WriteLine($"[EZIO] Ditado bloqueado: {DescreverErro(ex)}");
            if (_debug) Console.WriteLine($"[VOZ] Detalhe: {ex}");
            return ResultadoEscuta.Falha("Para isso, ligue o reconhecimento de fala online nas configurações de privacidade do Windows.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EZIO] Erro no ditado: {DescreverErro(ex)}");
            if (_debug) Console.WriteLine($"[VOZ] Detalhe: {ex}");
            return ResultadoEscuta.Falha("Erro no ditado.");
        }
    }

    /// <summary>
    /// Para de ouvir comandos (o microfone captaria a voz do próprio Ezio). Pode ser chamado
    /// de novo antes de retomar; a escuta só volta quando cada pausa tiver sido retomada.
    /// </summary>
    public async Task PausarAsync()
    {
        await _trava.WaitAsync();
        try
        {
            if (++_pausas > 1) return;
            _pausado = true;
            if (_reconhecedor == null) return;
            if (_debug) Console.WriteLine("[VOZ] Escuta pausada.");
            // Cancel e não Stop: o Stop espera terminar a frase em andamento, o que com ruído pode não acontecer.
            try { await _reconhecedor.ContinuousRecognitionSession.CancelAsync(); }
            catch (Exception ex) { if (_debug) Console.WriteLine($"[VOZ] Pausa: {ex.Message}"); }
        }
        finally { _trava.Release(); }
    }

    /// <summary>Desfaz uma <see cref="PausarAsync"/>.</summary>
    public async Task RetomarAsync()
    {
        await _trava.WaitAsync();
        try
        {
            if (_pausas == 0 || --_pausas > 0) return;
            _pausado = false;
            _ultimaMudanca = DateTime.Now;
            if (_reconhecedor == null) return;
            if (_debug) Console.WriteLine("[VOZ] Escuta retomada.");
            if (_reconstruirAoRetomar) { await ReconstruirComTravaAsync("pedido durante a pausa", true); return; }
            try { await _reconhecedor.ContinuousRecognitionSession.StartAsync(); }
            catch (Exception ex)
            {
                Console.WriteLine($"[EZIO] Não consegui voltar a ouvir ({DescreverErro(ex)}); recriando a escuta.");
                await ReconstruirComTravaAsync("falha ao retomar", false);
            }
        }
        finally { _trava.Release(); }
    }

    private async Task TratarResultadoAsync(SpeechRecognitionResult resultado)
    {
        if (_debug) Console.WriteLine($"[VOZ] Resultado: '{resultado.Text}' status={resultado.Status} confiança={resultado.Confidence} ({resultado.RawConfidence:F2})");
        if (resultado.Status != SpeechRecognitionResultStatus.Success) return;
        if (resultado.Confidence is SpeechRecognitionConfidence.Rejected or SpeechRecognitionConfidence.Low)
        {
            if (resultado.Text.Contains("ezio", StringComparison.OrdinalIgnoreCase)) await ConferirChamadoAsync(resultado);
            return;
        }
        string texto = resultado.Text.ToLowerInvariant().Trim();
        if (!FrasesVoz.Comandos.TryGetValue(texto, out var comando))
        {
            if (texto.StartsWith("ezio")) AtenderChamado(resultado);
            return;
        }

        Console.WriteLine($"[EZIO] Comando: '{resultado.Text}' ({resultado.Confidence})");
        Avisar(() => AoReconhecer?.Invoke(resultado.Text, comando));
        if (_aoComando != null) await _aoComando(comando);
    }

    // "Ezio" sozinho, ou "Ezio, ..." com um pedido: recorta o áudio da frase para o Azure transcrever.
    private void AtenderChamado(SpeechRecognitionResult resultado)
    {
        var duracao = resultado.PhraseDuration;
        bool comPedido = duracao > DuracaoSoONome || resultado.Text.Trim().Length > "ezio".Length;
        byte[]? audio = null;
        if (comPedido)
        {
            audio = _bufferAudio.Recortar(InicioDaFrase(resultado), DateTime.UtcNow);
        }
        Console.WriteLine(comPedido
            ? $"[EZIO] Chamado com um pedido ({duracao.TotalSeconds:0.0} s, {resultado.Confidence}; gravação de {audio!.Length / 32000.0:0.0} s, pico {BufferAudio.Pico(audio)}%)."
            : $"[EZIO] Chamado pelo nome ({resultado.Confidence}).");
        Avisar(() => AoChamar?.Invoke(audio, null));
    }

    // Com uma folga antes, para não cortar o "E" do nome.
    private static DateTime InicioDaFrase(SpeechRecognitionResult resultado) =>
        (resultado.PhraseStartTime.Year > 2000
            ? resultado.PhraseStartTime.UtcDateTime
            : DateTime.UtcNow - resultado.PhraseDuration - TimeSpan.FromSeconds(1)) - TimeSpan.FromSeconds(0.4);

    // O Windows dá nota baixa a quase todo "ezio + fala livre", mesmo quando acerta. Em vez de descartar
    // (o Alex chama e nada acontece) ou aceitar (acorda à toa), o Azure transcreve e decide se era o nome.
    private async Task ConferirChamadoAsync(SpeechRecognitionResult resultado)
    {
        string duvida = $"'{resultado.Text}' ({resultado.Confidence}, {resultado.RawConfidence:F2})";
        // Sozinho, o nome é curto demais para o Azure (já virou "Brasil" e "Régio"); o Windows acerta mais.
        // Então basta ele ter ouvido: bipa e espera o pedido. Um alarme falso custa um bipe.
        bool soONome = resultado.Text.Trim().Equals("ezio", StringComparison.OrdinalIgnoreCase);
        if (ReconhecedorLivre == null && !soONome)
        {
            Console.WriteLine($"[EZIO] Ignorado por pouca certeza: {duvida}.");
            return;
        }
        // Já há um chamado em conferência: esta frase é a continuação dele e entra na mesma gravação.
        if (!_conferencia.Wait(0)) return;
        try
        {
            while (_conferencias.TryPeek(out var antiga) && DateTime.UtcNow - antiga > TimeSpan.FromMinutes(1)) _conferencias.Dequeue();
            if (_conferencias.Count >= MaxConferenciasPorMinuto)
            {
                Console.WriteLine($"[EZIO] Ignorado, conferências demais neste minuto: {duvida}.");
                return;
            }
            _conferencias.Enqueue(DateTime.UtcNow);

            var inicio = InicioDaFrase(resultado);
            var transcricao = soONome || ReconhecedorLivre == null
                ? Task.FromResult<ResultadoEscuta?>(null)
                : ReconhecedorLivre.TranscreverAsync(_bufferAudio.Recortar(inicio, DateTime.UtcNow));
            // Com uma pausa curta depois do nome, o Windows entrega "ezio" e o pedido como duas frases.
            // Espera um instante para ver se vem mais; se vier, o Azure confere tudo junto.
            bool continuou = await Continuacao.EsperarAsync(() => _estado == SpeechRecognizerState.SpeechDetected, PausaDepoisDoNome, MaxPedido);
            var transcrito = await transcricao;
            if (continuou && ReconhecedorLivre != null && !_mudo && !_pausado)
                transcrito = await ReconhecedorLivre.TranscreverAsync(_bufferAudio.Recortar(inicio, DateTime.UtcNow)) ?? transcrito;
            if (_mudo || _pausado) return;
            if (Chamado.Resolver(soONome, transcrito?.Texto) is not { } chamado)
            {
                Console.WriteLine($"[EZIO] Conferido, não era comigo: {duvida}.");
                return;
            }
            Console.WriteLine($"[EZIO] Chamado conferido: {duvida}.");
            if (chamado.Comando == null)
            {
                Avisar(() => AoChamar?.Invoke(null, chamado.Pedido));
                return;
            }
            Avisar(() => AoReconhecer?.Invoke(transcrito!.Texto!, chamado.Comando));
            if (_aoComando != null) await _aoComando(chamado.Comando);
        }
        finally { _conferencia.Release(); }
    }

    // Vigia da escuta, a cada 2 s:
    // - "ouvindo" por mais de 8 s sem concluir nada (ruído contínuo): cancela; o Completed recria.
    // - nenhum sinal do microfone por muito tempo: recria preventivamente, porque a escuta pode ter
    //   ficado surda sem avisar (outro programa usou o microfone, o áudio do Windows mudou).
    private async Task VigiarAsync()
    {
        while (true)
        {
            await Task.Delay(2000);
            if (_pausado || _reconhecedor is not { } rec) continue;
            var parado = DateTime.Now - _ultimaMudanca;
            bool presoOuvindo = _estado is SpeechRecognizerState.SoundStarted or SpeechRecognizerState.SpeechDetected;
            try
            {
                if (presoOuvindo && parado.TotalSeconds >= 8)
                {
                    Console.WriteLine("[EZIO] Escuta travada (ruído contínuo?). Reiniciando...");
                    _ultimaMudanca = DateTime.Now;
                    await rec.ContinuousRecognitionSession.CancelAsync();
                }
                else if (parado >= RevisaoPreventiva)
                {
                    await ReconstruirAsync("revisão preventiva", registrar: _debug);
                }
            }
            catch (Exception ex) { Console.WriteLine($"[EZIO] Falha ao reiniciar a escuta: {ex.Message}"); }
        }
    }

    // O rosto fica bravo antes da fala de erro; a mensagem vai como Resposta para aparecer na ilha.
    private void FalarErro(string mensagem)
    {
        Avisar(() => AoErro?.Invoke());
        Fala.Responder(mensagem, TipoFala.Resposta);
    }

    // Um gancho com defeito não pode derrubar o reconhecedor.
    private static void Avisar(Action gancho)
    {
        try { gancho(); }
        catch (Exception ex) { Console.WriteLine($"[EZIO] Falha ao publicar evento: {ex.Message}"); }
    }

    private static string DescreverErro(Exception ex) => (uint)ex.HResult switch
    {
        HRESULT_PRIVACIDADE_FALA_RECUSADA => "o reconhecimento de fala online está desligado nas configurações de privacidade do Windows.",
        HRESULT_SEM_MICROFONE => "nenhum microfone encontrado.",
        _ when ex is UnauthorizedAccessException => "o Windows bloqueou o acesso ao microfone (Privacidade > Microfone > permitir apps da área de trabalho).",
        _ => ex.Message
    };
}

/// <summary>A gramática SRGS dos comandos, gravada num arquivo (o reconhecedor do Windows só a lê de lá).</summary>
public static class GramaticaComandos
{
    public static string Montar(IEnumerable<string> frases)
    {
        var itens = string.Join("\n", frases.Select(f => $"      <item>{System.Security.SecurityElement.Escape(f)}</item>"));
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <grammar version="1.0" xml:lang="pt-BR" root="comandos" xmlns="http://www.w3.org/2001/06/grammar">
              <rule id="comandos" scope="public">
                <one-of>
            {itens}
                  <item>ezio</item>
                  <item>ezio <ruleref special="GARBAGE"/></item>
                </one-of>
              </rule>
            </grammar>
            """;
    }

    public static string Gravar()
    {
        string pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ezio");
        Directory.CreateDirectory(pasta);
        string caminho = Path.Combine(pasta, "gramatica-comandos.xml");
        File.WriteAllText(caminho, Montar(FrasesVoz.Comandos.Keys), new System.Text.UTF8Encoding(false));
        return caminho;
    }
}
