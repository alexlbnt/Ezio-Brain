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

                var vozes = synth.GetInstalledVoices();
                var voz = vozes.FirstOrDefault(v => v.VoiceInfo.Name.Contains("Daniel"))
                       ?? vozes.FirstOrDefault(v => v.VoiceInfo.Culture.Name == "pt-BR" && v.VoiceInfo.Gender == VoiceGender.Male);
                if (voz != null) synth.SelectVoice(voz.VoiceInfo.Name);

                synth.Speak(texto);
            }
            catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao falar: {ex.Message}"); }
        });
    }

    /// <summary>Fala sem esperar terminar.</summary>
    public static void Responder(string texto) => _ = FalarAsync(texto);
}
