using Ezio.Contratos;

namespace EzioHost.Voz;

/// <summary>A fala do Ezio: pausa a escuta, avisa o rosto e a ilha, e toca o áudio gerado pela <see cref="VozEzio"/>.</summary>
public static class Fala
{
    // Espera após falar antes de voltar a ouvir, para o fim da fala (e o eco) não ser captado.
    private static readonly TimeSpan EsperaAposFalar = TimeSpan.FromMilliseconds(300);

    private static Func<Task>? _antesDeFalar;
    private static Func<Task>? _depoisDeFalar;
    private static Action<string, TipoFala>? _aoComecar;
    private static Action? _aoTerminar;
    private static VozEzio _voz = new(null, new SintetizadorWindows(), TimeProvider.System);

    /// <summary>Troca quem gera o áudio (sem isso, só a voz do Windows).</summary>
    public static void ConfigurarVoz(VozEzio voz) => _voz = voz;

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

    // Gera o áudio (Azure ou Windows, ver VozEzio) e toca. Uma falha só é registrada: a escuta precisa voltar.
    private static async Task SintetizarAsync(string texto)
    {
        try
        {
            var audio = await _voz.ObterAudioAsync(texto);
            await ReprodutorAudio.TocarAsync(audio);
        }
        catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao falar: {ex.Message}"); }
    }

    /// <summary>Começa a gerar o áudio de uma frase que será falada em seguida (modo conversa).</summary>
    public static void Preparar(string texto) => _voz.Preparar(texto);

    private static readonly Lazy<byte[]> Bipe = new(GerarBipe);

    /// <summary>Toca o som de "estou ouvindo" (dois tons curtos, subindo).</summary>
    public static async Task BiparAsync()
    {
        try { await ReprodutorAudio.TocarAsync(Bipe.Value); }
        catch (Exception ex) { Console.WriteLine($"[VOZ] Falha ao bipar: {ex.Message}"); }
    }

    // WAV PCM 16 bits mono 24 kHz, gerado uma vez: 880 Hz e 1320 Hz, com rampa para não estalar.
    private static byte[] GerarBipe()
    {
        const int taxa = 24000;
        var amostras = new List<short>();
        foreach (var (freq, ms) in new[] { (880.0, 70), (1320.0, 90) })
        {
            int n = taxa * ms / 1000;
            for (int i = 0; i < n; i++)
            {
                double rampa = Math.Min(1, Math.Min(i, n - i) / (taxa * 0.008));
                amostras.Add((short)(Math.Sin(2 * Math.PI * freq * i / taxa) * rampa * 9000));
            }
        }
        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        int dados = amostras.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + dados); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(taxa); w.Write(taxa * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dados);
        foreach (var a in amostras) w.Write(a);
        w.Flush();
        return ms2.ToArray();
    }

    /// <summary>Fala sem esperar terminar.</summary>
    public static void Responder(string texto, TipoFala tipo = TipoFala.Confirmacao) => _ = FalarAsync(texto, tipo);
}
