using System.Speech.Synthesis;
using Ezio.Contratos;

namespace EzioHost.Voz;

/// <summary>Síntese de voz (SAPI), preferindo a voz masculina "Daniel" em pt-BR.</summary>
public static class Fala
{
    // Espera após falar antes de voltar a ouvir, para o fim da fala (e o eco) não ser captado.
    private static readonly TimeSpan EsperaAposFalar = TimeSpan.FromMilliseconds(300);

    private static Func<Task>? _antesDeFalar;
    private static Func<Task>? _depoisDeFalar;
    private static Action<string, TipoFala>? _aoComecar;
    private static Action? _aoTerminar;

    /// <summary>Liga a fala à escuta: o Ezio para de ouvir enquanto fala (ver <see cref="Ouvido.PausarAsync"/>).</summary>
    public static void ConfigurarPausaDaEscuta(Func<Task> antesDeFalar, Func<Task> depoisDeFalar)
    {
        _antesDeFalar = antesDeFalar;
        _depoisDeFalar = depoisDeFalar;
    }

    /// <summary>
    /// Avisa quando uma fala começa e termina (rosto e canal de eventos). Os ganchos são chamados
    /// de threads do pool e não podem lançar nem demorar.
    /// </summary>
    public static void ConfigurarEventos(Action<string, TipoFala> aoComecar, Action aoTerminar)
    {
        _aoComecar = aoComecar;
        _aoTerminar = aoTerminar;
    }

    public static async Task FalarAsync(string texto, TipoFala tipo = TipoFala.Confirmacao)
    {
        if (_antesDeFalar != null) await _antesDeFalar();
        try
        {
            Avisar(() => _aoComecar?.Invoke(texto, tipo));
            await SintetizarAsync(texto);
        }
        finally
        {
            // Antes da espera de eco: a fala em si já acabou.
            Avisar(() => _aoTerminar?.Invoke());
            if (_depoisDeFalar != null)
            {
                await Task.Delay(EsperaAposFalar);
                await _depoisDeFalar();
            }
        }
    }

    // Um gancho com defeito não pode impedir a escuta de ser retomada.
    private static void Avisar(Action gancho)
    {
        try { gancho(); }
        catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao publicar evento de fala: {ex.Message}"); }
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
    public static void Responder(string texto, TipoFala tipo = TipoFala.Confirmacao) => _ = FalarAsync(texto, tipo);
}
