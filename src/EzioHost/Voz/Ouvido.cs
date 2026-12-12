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

            // Microfone padrão trocado (fone conectado, outro app assumiu o áudio): o reconhecedor
            // continua preso ao antigo e fica surdo sem avisar.
            Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged += (_, _) =>
                _ = ReconstruirAsync("o microfone padrão mudou");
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
        rec.Constraints.Add(new SpeechRecognitionListConstraint(FrasesVoz.Comandos.Keys, "comandos"));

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
    public async Task<ResultadoEscuta> OuvirLivreAsync(TimeSpan silencioInicial)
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
        if (resultado.Confidence is SpeechRecognitionConfidence.Rejected or SpeechRecognitionConfidence.Low) return;
        if (!FrasesVoz.Comandos.TryGetValue(resultado.Text.ToLowerInvariant(), out var comando)) return;

        Console.WriteLine($"[EZIO] Comando: '{resultado.Text}' ({resultado.Confidence})");
        Avisar(() => AoReconhecer?.Invoke(resultado.Text, comando));
        if (_aoComando != null) await _aoComando(comando);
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
