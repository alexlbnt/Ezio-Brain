using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EzioHost.Voz;

/// <summary>
/// Os últimos segundos do microfone, em PCM 16 kHz, 16 bits, mono, com a hora de cada amostra.
/// Fica só na memória: serve para recortar o "Ezio, ..." que o Windows reconheceu e mandar ao Azure.
/// </summary>
public sealed class BufferAudio
{
    public const int Taxa = 16000;

    private readonly short[] _amostras;
    private long _total;          // amostras recebidas desde o início
    private DateTime _fimUtc;     // hora da última amostra recebida
    private readonly object _trava = new();

    public BufferAudio(TimeSpan duracao) => _amostras = new short[(int)(duracao.TotalSeconds * Taxa)];

    public void Acrescentar(ReadOnlySpan<short> novas, DateTime fimUtc)
    {
        lock (_trava)
        {
            foreach (var a in novas) _amostras[(int)(_total++ % _amostras.Length)] = a;
            _fimUtc = fimUtc;
        }
    }

    /// <summary>Volume das últimas amostras, de 0 (silêncio, -60 dB ou menos) a 100 (-10 dB ou mais).</summary>
    public int Nivel(TimeSpan janela)
    {
        lock (_trava)
        {
            int n = (int)Math.Min(Math.Min(_total, _amostras.Length), janela.TotalSeconds * Taxa);
            if (n <= 0) return 0;
            double soma = 0;
            for (long i = _total - n; i < _total; i++)
            {
                double a = _amostras[(int)(i % _amostras.Length)] / 32768.0;
                soma += a * a;
            }
            return NivelDe(Math.Sqrt(soma / n));
        }
    }

    /// <summary>Converte um valor RMS (0 a 1) na escala de 0 a 100.</summary>
    public static int NivelDe(double rms)
    {
        if (rms <= 0) return 0;
        double db = 20 * Math.Log10(rms);
        return (int)Math.Round(Math.Clamp((db + 60) / 50 * 100, 0, 100));
    }

    /// <summary>Pico de um trecho PCM 16 bits, de 0 a 100 (para o log dizer se o recorte tinha som).</summary>
    public static int Pico(byte[] pcm)
    {
        int pico = 0;
        for (int i = 0; i + 1 < pcm.Length; i += 2) pico = Math.Max(pico, Math.Abs((int)BitConverter.ToInt16(pcm, i)));
        return pico * 100 / 32768;
    }

    /// <summary>O áudio entre os dois instantes (cortado ao que ainda está guardado), em bytes PCM 16 bits.</summary>
    public byte[] Recortar(DateTime inicioUtc, DateTime fimUtc)
    {
        lock (_trava)
        {
            if (_total == 0 || fimUtc <= inicioUtc) return [];
            long primeiraGuardada = Math.Max(0, _total - _amostras.Length);
            long Indice(DateTime t) => _total - (long)((_fimUtc - t).TotalSeconds * Taxa);
            long de = Math.Clamp(Indice(inicioUtc), primeiraGuardada, _total);
            long ate = Math.Clamp(Indice(fimUtc), primeiraGuardada, _total);
            var bytes = new byte[(ate - de) * 2];
            for (long i = de; i < ate; i++)
            {
                short a = _amostras[(int)(i % _amostras.Length)];
                bytes[(i - de) * 2] = (byte)a;
                bytes[(i - de) * 2 + 1] = (byte)(a >> 8);
            }
            return bytes;
        }
    }

    /// <summary>Converte um bloco do formato do microfone (float 32 ou PCM 16, qualquer taxa e canais) para 16 kHz mono.</summary>
    public static short[] Converter(ReadOnlySpan<byte> dados, int taxa, int canais, bool ehFloat)
    {
        int bytesPorAmostra = ehFloat ? 4 : 2;
        int quadros = dados.Length / (bytesPorAmostra * canais);
        if (quadros == 0) return [];
        var mono = new float[quadros];
        for (int q = 0; q < quadros; q++)
        {
            float soma = 0;
            for (int c = 0; c < canais; c++)
            {
                int pos = (q * canais + c) * bytesPorAmostra;
                soma += ehFloat ? BitConverter.ToSingle(dados.Slice(pos, 4)) : BitConverter.ToInt16(dados.Slice(pos, 2)) / 32768f;
            }
            mono[q] = soma / canais;
        }

        // Reamostragem por média de janela (suficiente para voz).
        int saida = (int)((long)quadros * Taxa / taxa);
        var resultado = new short[saida];
        double passo = (double)taxa / Taxa;
        for (int i = 0; i < saida; i++)
        {
            int ini = (int)(i * passo), fim = Math.Max(ini + 1, Math.Min(quadros, (int)((i + 1) * passo)));
            float media = 0;
            for (int j = ini; j < fim; j++) media += mono[j];
            media /= fim - ini;
            resultado[i] = (short)Math.Clamp(media * 32767f, short.MinValue, short.MaxValue);
        }
        return resultado;
    }
}

/// <summary>Grava continuamente o microfone padrão no <see cref="BufferAudio"/> (WASAPI compartilhado).</summary>
public sealed class GravadorMicrofone : IDisposable
{
    // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT: o formato que o WASAPI costuma entregar.
    private static readonly Guid SubtipoFloat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly BufferAudio _buffer;
    private WasapiCapture? _captura;
    private readonly object _trava = new();

    public GravadorMicrofone(BufferAudio buffer) => _buffer = buffer;

    public void Iniciar()
    {
        lock (_trava)
        {
            Parar();
            try
            {
                var captura = new WasapiCapture();
                var formato = captura.WaveFormat;
                bool ehFloat = formato.Encoding == WaveFormatEncoding.IeeeFloat
                    || (formato is WaveFormatExtensible ext && ext.SubFormat == SubtipoFloat);
                captura.DataAvailable += (_, e) =>
                {
                    var amostras = BufferAudio.Converter(e.Buffer.AsSpan(0, e.BytesRecorded), formato.SampleRate, formato.Channels, ehFloat);
                    _buffer.Acrescentar(amostras, DateTime.UtcNow);
                };
                captura.RecordingStopped += (_, e) =>
                {
                    if (e.Exception != null) Console.WriteLine($"[EZIO] Gravação do microfone parou: {e.Exception.Message}");
                };
                captura.StartRecording();
                _captura = captura;
            }
            catch (Exception ex) { Console.WriteLine($"[EZIO] Não consegui gravar o microfone: {ex.Message}"); }
        }
    }

    /// <summary>Solta o microfone (o Windows deixa de mostrar que ele está em uso por aqui).</summary>
    public void Pausar()
    {
        lock (_trava) Parar();
    }

    private void Parar()
    {
        if (_captura == null) return;
        try { _captura.StopRecording(); } catch { }
        _captura.Dispose();
        _captura = null;
    }

    public void Dispose()
    {
        lock (_trava) Parar();
    }
}
