using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;

namespace EzioHost.Voz;

/// <summary>Reconhece uma frase livre. Devolve null quando não pôde tentar (aí o <see cref="Ouvido"/> usa o ditado do Windows).</summary>
public interface IReconhecedorLivre
{
    string Nome { get; }
    Task<ResultadoEscuta?> OuvirAsync(TimeSpan silencioInicial);
    /// <summary>Transcreve áudio já gravado (PCM 16 kHz, 16 bits, mono). Null: não pôde tentar.</summary>
    Task<ResultadoEscuta?> TranscreverAsync(byte[] audio);
}

/// <summary>
/// Fala livre (conversa e anotações) pelo Azure Speech, bem mais preciso que o ditado online do Windows,
/// que encerra sozinho com qualquer ruído. Usa a mesma chave e região da voz.
/// </summary>
public sealed class ReconhecedorAzure : IReconhecedorLivre
{
    /// <summary>Silêncio que marca o fim da frase: curto o bastante para a conversa fluir, longo para pausas naturais.</summary>
    private const int SilencioFinalMs = 1200;

    private readonly SpeechConfig _config;

    // Sem dica, o Azure ouve "Ezio" como "Décimo", "É cio"... A lista de frases puxa para o nome certo.
    private static readonly string[] Palavras = ["Ezio", "Alex", "Spotify"];

    private static void Vocabulario(SpeechRecognizer reconhecedor)
    {
        var lista = PhraseListGrammar.FromRecognizer(reconhecedor);
        foreach (var p in Palavras) lista.AddPhrase(p);
    }

    public ReconhecedorAzure(string chave, string regiao)
    {
        _config = SpeechConfig.FromSubscription(chave, regiao);
        // Por padrão o Azure troca por "*****" o que acha ser palavrão, e às vezes confunde "Ezio" ou o pedido com um.
        _config.SetProfanity(ProfanityOption.Raw);
        _config.SpeechRecognitionLanguage = "pt-BR";
        _config.SetProperty(PropertyId.Speech_SegmentationSilenceTimeoutMs, SilencioFinalMs.ToString());
    }

    public string Nome => "Azure";

    public async Task<ResultadoEscuta?> TranscreverAsync(byte[] audio)
    {
        try
        {
            using var fluxo = AudioInputStream.CreatePushStream(AudioStreamFormat.GetWaveFormatPCM(16000, 16, 1));
            using var config = AudioConfig.FromStreamInput(fluxo);
            using var reconhecedor = new SpeechRecognizer(_config, config);
            Vocabulario(reconhecedor);
            var partes = new List<string>();
            string? erro = null;
            var fim = new TaskCompletionSource();
            reconhecedor.Recognized += (_, e) =>
            {
                if (e.Result.Reason == ResultReason.RecognizedSpeech && !string.IsNullOrWhiteSpace(e.Result.Text)) partes.Add(e.Result.Text.Trim());
            };
            reconhecedor.Canceled += (_, e) =>
            {
                if (e.Reason == CancellationReason.Error) erro = $"{e.ErrorCode}: {e.ErrorDetails}";
                fim.TrySetResult();
            };
            reconhecedor.SessionStopped += (_, _) => fim.TrySetResult();

            await reconhecedor.StartContinuousRecognitionAsync();
            fluxo.Write(audio);
            fluxo.Close(); // fim do áudio: a sessão para sozinha depois de processar tudo
            if (await Task.WhenAny(fim.Task, Task.Delay(TimeSpan.FromSeconds(15))) != fim.Task)
                Console.WriteLine("[EZIO] Azure demorou para transcrever o pedido.");
            await reconhecedor.StopContinuousRecognitionAsync();

            if (erro != null)
            {
                Console.WriteLine($"[EZIO] Azure falhou ao transcrever ({erro}).");
                return null;
            }
            string texto = string.Join(' ', partes);
            Console.WriteLine($"[EZIO] Azure transcreveu ({audio.Length / 32000.0:0.0} s): '{texto}'");
            return texto.Length == 0 ? ResultadoEscuta.NaoEntendido : ResultadoEscuta.DeFrase(texto);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EZIO] Azure falhou ao transcrever: {ex.Message}");
            return null;
        }
    }

    public async Task<ResultadoEscuta?> OuvirAsync(TimeSpan silencioInicial)
    {
        try
        {
            _config.SetProperty(PropertyId.SpeechServiceConnection_InitialSilenceTimeoutMs, ((int)silencioInicial.TotalMilliseconds).ToString());
            using var audio = AudioConfig.FromDefaultMicrophoneInput();
            using var reconhecedor = new SpeechRecognizer(_config, audio);
            Vocabulario(reconhecedor);
            var r = await reconhecedor.RecognizeOnceAsync();

            switch (r.Reason)
            {
                case ResultReason.RecognizedSpeech:
                    Console.WriteLine($"[EZIO] Azure ouviu: '{r.Text}'");
                    return string.IsNullOrWhiteSpace(r.Text) ? ResultadoEscuta.NaoEntendido : ResultadoEscuta.DeFrase(r.Text.Trim());
                case ResultReason.NoMatch:
                    var motivo = NoMatchDetails.FromResult(r).Reason;
                    Console.WriteLine($"[EZIO] Azure não reconheceu ({motivo}).");
                    return motivo is NoMatchReason.InitialSilenceTimeout or NoMatchReason.InitialBabbleTimeout
                        ? ResultadoEscuta.Silencio
                        : ResultadoEscuta.NaoEntendido;
                case ResultReason.Canceled:
                    var cancelamento = CancellationDetails.FromResult(r);
                    Console.WriteLine($"[EZIO] Azure falhou ao ouvir ({cancelamento.ErrorCode}): {cancelamento.ErrorDetails}");
                    return null;
                default:
                    Console.WriteLine($"[EZIO] Azure: resultado inesperado {r.Reason}.");
                    return ResultadoEscuta.NaoEntendido;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EZIO] Azure falhou ao ouvir: {ex.Message}");
            return null;
        }
    }
}
