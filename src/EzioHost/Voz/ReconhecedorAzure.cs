using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;

namespace EzioHost.Voz;

/// <summary>Reconhece uma frase livre. Devolve null quando não pôde tentar (aí o <see cref="Ouvido"/> usa o ditado do Windows).</summary>
public interface IReconhecedorLivre
{
    string Nome { get; }
    Task<ResultadoEscuta?> OuvirAsync(TimeSpan silencioInicial);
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

    public ReconhecedorAzure(string chave, string regiao)
    {
        _config = SpeechConfig.FromSubscription(chave, regiao);
        _config.SpeechRecognitionLanguage = "pt-BR";
        _config.SetProperty(PropertyId.Speech_SegmentationSilenceTimeoutMs, SilencioFinalMs.ToString());
    }

    public string Nome => "Azure";

    public async Task<ResultadoEscuta?> OuvirAsync(TimeSpan silencioInicial)
    {
        try
        {
            _config.SetProperty(PropertyId.SpeechServiceConnection_InitialSilenceTimeoutMs, ((int)silencioInicial.TotalMilliseconds).ToString());
            using var audio = AudioConfig.FromDefaultMicrophoneInput();
            using var reconhecedor = new SpeechRecognizer(_config, audio);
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
