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

    // Ganchos de publicação (rosto e canal de eventos). Rodam na thread do reconhecedor:
    // são baratos e nunca lançam (ver Avisar), para não atrapalhar a escuta.
    /// <summary>Frase reconhecida e o comando interno correspondente.</summary>
    public Action<string, string>? AoReconhecer { get; set; }
    /// <summary>true quando o reconhecedor detecta fala; false ao sair desse estado.</summary>
    public Action<bool>? AoOuvir { get; set; }
    /// <summary>Chamado antes de falar uma mensagem de erro do ditado.</summary>
    public Action? AoErro { get; set; }

    /// <summary>Começa a ouvir. <paramref name="aoComando"/> recebe o comando interno (ex.: "acordar").</summary>
    public async Task IniciarAsync(Func<string, Task> aoComando)
    {
        _aoComando = aoComando;
        try
        {
            var rec = new SpeechRecognizer(new Language("pt-BR"));
            rec.Constraints.Add(new SpeechRecognitionListConstraint(FrasesVoz.Comandos.Keys, "comandos"));

            var compilacao = await rec.CompileConstraintsAsync();
            if (compilacao.Status != SpeechRecognitionResultStatus.Success)
            {
                Console.WriteLine($"ERRO CRÍTICO: não consegui preparar os comandos de voz ({compilacao.Status}).");
                return;
            }

            // Sem isso a sessão contínua encerra sozinha após um período de silêncio.
            rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);

            // Com ruído ambiente o reconhecedor pode nunca detectar o fim da fala e ficar preso.
            // Os tempos ficam no padrão (encurtá-los cortava as frases); o vigia resolve o travamento.
            rec.StateChanged += (s, e) =>
            {
                _estado = e.State;
                _ultimaMudanca = DateTime.Now;
                Avisar(() => AoOuvir?.Invoke(e.State == SpeechRecognizerState.SpeechDetected));
                if (_debug) Console.WriteLine($"[VOZ] Estado: {e.State}");
            };

            // Diagnóstico: defina EZIO_DEBUG_VOZ=1 para ver o que o reconhecedor está captando.
            if (_debug)
                rec.HypothesisGenerated += (s, e) => Console.WriteLine($"[VOZ] Ouvindo: '{e.Hypothesis.Text}'");

            _ = Task.Run(() => VigiarTravamentoAsync(rec));

            rec.ContinuousRecognitionSession.ResultGenerated += async (s, e) =>
            {
                _ultimaMudanca = DateTime.Now;
                try { await TratarResultadoAsync(e.Result); }
                catch (Exception ex) { Console.WriteLine($"[EZIO] Erro ao executar comando: {ex.Message}"); }
            };

            rec.ContinuousRecognitionSession.Completed += async (s, e) =>
            {
                if (_pausado) return; // parada intencional (fala ou ditado)
                Console.WriteLine($"[EZIO] Escuta encerrada ({e.Status}). Reiniciando...");
                await Task.Delay(1000);
                await _trava.WaitAsync();
                try
                {
                    if (_pausado) return; // pausou durante a espera; quem pausou retoma
                    await rec.ContinuousRecognitionSession.StartAsync();
                }
                catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: não consegui voltar a ouvir: {DescreverErro(ex)}"); }
                finally { _trava.Release(); }
            };

            _reconhecedor = rec;
            await rec.ContinuousRecognitionSession.StartAsync();

            Console.WriteLine("===========================================");
            Console.WriteLine("                EZIO ONLINE                ");
            Console.WriteLine("             Diga: 'Ezio acordar'          ");
            Console.WriteLine("===========================================");
        }
        catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: {DescreverErro(ex)}"); }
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
                case DesfechoEscuta.Silencio: FalarErro("Não entendi a anotação."); return null;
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
            if (_debug) Console.WriteLine($"[VOZ] Ditado: status={resultado.Status} texto='{resultado.Text}'");

            if (resultado.Status == SpeechRecognitionResultStatus.Success)
                return string.IsNullOrWhiteSpace(resultado.Text) ? ResultadoEscuta.Silencio : ResultadoEscuta.DeFrase(resultado.Text.Trim());
            if (resultado.Status == SpeechRecognitionResultStatus.TimeoutExceeded)
                return ResultadoEscuta.Silencio;
            if (resultado.Status == SpeechRecognitionResultStatus.NetworkFailure)
                return ResultadoEscuta.Falha("Estou sem internet para entender o que você diz.");
            return ResultadoEscuta.Silencio; // áudio ruim, cancelado etc.: tratado como "não ouvi"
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
            try { await _reconhecedor.ContinuousRecognitionSession.StartAsync(); }
            catch (Exception ex) { Console.WriteLine($"ERRO CRÍTICO: não consegui voltar a ouvir: {DescreverErro(ex)}"); }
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

    // Se ficar "ouvindo" por mais de 8 s sem concluir nada, cancela a sessão;
    // o evento Completed reinicia a escuta.
    private async Task VigiarTravamentoAsync(SpeechRecognizer rec)
    {
        while (true)
        {
            await Task.Delay(2000);
            bool presoOuvindo = _estado is SpeechRecognizerState.SoundStarted or SpeechRecognizerState.SpeechDetected;
            if (_pausado || !presoOuvindo || (DateTime.Now - _ultimaMudanca).TotalSeconds < 8) continue;

            Console.WriteLine("[EZIO] Escuta travada (ruído contínuo?). Reiniciando...");
            _ultimaMudanca = DateTime.Now;
            try { await rec.ContinuousRecognitionSession.CancelAsync(); }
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
