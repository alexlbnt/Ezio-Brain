using System.Speech.Synthesis;

namespace EzioHost.Voz;

/// <summary>Síntese de voz (SAPI), preferindo a voz masculina "Daniel" em pt-BR.</summary>
public static class Fala
{
    public static Task FalarAsync(string texto)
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
