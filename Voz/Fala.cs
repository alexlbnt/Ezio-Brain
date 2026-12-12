using System.Speech.Synthesis;

namespace EzioHost.Voz;

/// <summary>Síntese de voz (SAPI), preferindo a voz masculina "Daniel" em pt-BR.</summary>
public static class Fala
{
    // Espera após falar antes de voltar a ouvir, para o fim da fala (e o eco) não ser captado.
    private static readonly TimeSpan EsperaAposFalar = TimeSpan.FromMilliseconds(300);

    private static Func<Task>? _antesDeFalar;
    private static Func<Task>? _depoisDeFalar;

    /// <summary>Liga a fala à escuta: o Ezio para de ouvir enquanto fala (ver <see cref="Ouvido.PausarAsync"/>).</summary>
    public static void ConfigurarPausaDaEscuta(Func<Task> antesDeFalar, Func<Task> depoisDeFalar)
    {
        _antesDeFalar = antesDeFalar;
        _depoisDeFalar = depoisDeFalar;
    }

    public static async Task FalarAsync(string texto)
    {
        if (_antesDeFalar != null) await _antesDeFalar();
        try
        {
            await SintetizarAsync(texto);
        }
        finally
        {
            if (_depoisDeFalar != null)
            {
                await Task.Delay(EsperaAposFalar);
                await _depoisDeFalar();
            }
        }
    }

    private static Task SintetizarAsync(string texto)
    {
        return Task.Run(() =>
        {
            try
            {
                using var synth = new SpeechSynthesizer();
                synth.SetOutputToDefaultAudioDevice();
                synth.Rate = 2; // voz acelerada

                var vozes = synth.GetInstalledVoices().Select(v => v.VoiceInfo).OfType<VoiceInfo>().ToList();
                var voz = vozes.FirstOrDefault(v => v.Name?.Contains("Daniel") == true)
                       ?? vozes.FirstOrDefault(v => v.Culture?.Name == "pt-BR" && v.Gender == VoiceGender.Male);
                if (voz?.Name != null) synth.SelectVoice(voz.Name);

                synth.Speak(texto);
            }
            catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao falar: {ex.Message}"); }
        });
    }

    /// <summary>Fala sem esperar terminar.</summary>
    public static void Responder(string texto) => _ = FalarAsync(texto);
}
