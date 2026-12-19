using System.ComponentModel;
using System.IO;
using System.Media;
using Ezio.Contratos;
using Ezio.Ilha.Estado;
using Microsoft.Win32;

namespace Ezio.Ilha.Sistema;

// Sons curtos e baixos que acompanham o rosto: acordar, dormir, pensar, erro e as emoções.
// São gerados na memória (senoides com envelope), sem arquivos. Ligar/desligar fica no registro.
public sealed class Sons
{
    private const string ChaveRegistro = @"Software\Ezio";
    private const string ValorRegistro = "SonsDaIlha";
    private const int Taxa = 22050;
    private static readonly TimeSpan IntervaloMinimo = TimeSpan.FromMilliseconds(250);

    public enum Som { Ligado, Acordar, Dormir, Pensar, Erro, Feliz, Animado, Surpreso, Triste, Confuso, Mudo, Religado }

    private readonly Dictionary<Som, SoundPlayer> _tocadores = [];
    private DateTime _ultimo = DateTime.MinValue;
    private bool? _ligados;

    public bool Ligados
    {
        get => _ligados ??= LerRegistro();
        set
        {
            _ligados = value;
            try
            {
                using var chave = Registry.CurrentUser.CreateSubKey(ChaveRegistro);
                chave.SetValue(ValorRegistro, value ? 1 : 0, RegistryValueKind.DWord);
            }
            catch (Exception e) { LogIlha.Erro("gravar a opção de sons", e); }
        }
    }

    public void Tocar(Som som)
    {
        if (!Ligados) return;
        var agora = DateTime.UtcNow;
        if (agora - _ultimo < IntervaloMinimo) return; // nada de sons empilhados
        _ultimo = agora;
        try
        {
            if (!_tocadores.TryGetValue(som, out var tocador))
            {
                tocador = new SoundPlayer(new MemoryStream(Gerar(som)));
                tocador.Load();
                _tocadores[som] = tocador;
            }
            tocador.Play(); // assíncrono: não segura a interface
        }
        catch (Exception e) { LogIlha.Erro($"tocar o som {som}", e); }
    }

    private static bool LerRegistro()
    {
        try
        {
            using var chave = Registry.CurrentUser.OpenSubKey(ChaveRegistro);
            return chave?.GetValue(ValorRegistro) is not int valor || valor != 0;
        }
        catch { return true; }
    }

    // ---------- Síntese ----------

    // (frequência inicial, final, início em s, duração em s, volume relativo)
    private record Nota(double De, double Para, double Inicio, double Duracao, double Volume = 1);

    private static byte[] Gerar(Som som)
    {
        Nota[] notas = som switch
        {
            Som.Ligado => [new(660, 660, 0, 0.09), new(880, 880, 0.08, 0.09), new(1320, 1320, 0.16, 0.18, 0.8)],
            Som.Acordar => [new(520, 520, 0, 0.08, 0.7), new(780, 780, 0.07, 0.08, 0.8), new(1040, 1040, 0.14, 0.14, 0.7)],
            Som.Dormir => [new(620, 380, 0, 0.35, 0.5)],
            Som.Pensar => [new(1180, 1180, 0, 0.035, 0.45), new(1480, 1480, 0.07, 0.035, 0.45)],
            Som.Erro => [new(330, 330, 0, 0.12, 0.9), new(220, 220, 0.13, 0.18, 0.9)],
            Som.Feliz => [new(1046, 1046, 0, 0.06, 0.55), new(1318, 1318, 0.05, 0.06, 0.55), new(1568, 1568, 0.10, 0.12, 0.5)],
            Som.Animado => [new(784, 784, 0, 0.05, 0.55), new(1046, 1046, 0.045, 0.05, 0.55), new(1318, 1318, 0.09, 0.05, 0.55), new(1568, 1568, 0.135, 0.14, 0.55)],
            Som.Surpreso => [new(520, 1150, 0, 0.16, 0.6)],
            Som.Triste => [new(520, 340, 0, 0.42, 0.5)],
            Som.Confuso => [new(700, 560, 0, 0.12, 0.5), new(560, 760, 0.12, 0.16, 0.5)],
            Som.Mudo => [new(880, 880, 0, 0.07, 0.6), new(587, 587, 0.08, 0.14, 0.6)],
            Som.Religado => [new(587, 587, 0, 0.07, 0.6), new(880, 880, 0.08, 0.14, 0.6)],
            _ => [],
        };
        double total = notas.Max(n => n.Inicio + n.Duracao) + 0.05;
        var amostras = new double[(int)(total * Taxa)];
        foreach (var n in notas)
        {
            int inicio = (int)(n.Inicio * Taxa), duracao = (int)(n.Duracao * Taxa);
            double fase = 0;
            for (int i = 0; i < duracao && inicio + i < amostras.Length; i++)
            {
                double p = (double)i / duracao;
                double freq = n.De + (n.Para - n.De) * p;
                fase += 2 * Math.PI * freq / Taxa;
                double ataque = Math.Min(1, i / (0.006 * Taxa));
                double envelope = ataque * Math.Exp(-3.2 * p) * (1 - Math.Pow(p, 8));
                // Um pouco do segundo harmônico deixa o som menos "bipe de micro-ondas".
                amostras[inicio + i] += n.Volume * envelope * (Math.Sin(fase) + 0.18 * Math.Sin(2 * fase));
            }
        }
        const double volume = 0.16; // baixinho: é um detalhe, não um alarme
        return Wav(amostras.Select(a => (short)Math.Clamp(a * volume * short.MaxValue, short.MinValue, short.MaxValue)).ToArray());
    }

    private static byte[] Wav(short[] pcm)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Taxa); w.Write(Taxa * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length * 2);
        foreach (var a in pcm) w.Write(a);
        w.Flush();
        return ms.ToArray();
    }
}

// Decide qual som toca em cada mudança do rosto. Ruído que o faz "ouvir" enquanto dorme não conta como acordar.
public sealed class SonsDoRosto
{
    private readonly Sons _sons;
    private readonly EstadoIlha _estado;
    private Humor? _anterior;
    private bool? _mudo;
    private bool _dormindo;
    private bool _conectado;

    public SonsDoRosto(Sons sons, EstadoIlha estado)
    {
        _sons = sons;
        _estado = estado;
        estado.PropertyChanged += AoMudar;
    }

    private void AoMudar(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EstadoIlha.Conectado))
        {
            if (_estado.Conectado && !_conectado) _sons.Tocar(Sons.Som.Ligado);
            _conectado = _estado.Conectado;
            if (!_conectado) { _anterior = null; _mudo = null; }
            return;
        }
        if (e.PropertyName != nameof(EstadoIlha.Dados) || _estado.Dados is not { } dados) return;

        if (_mudo is { } mudoAntes && mudoAntes != dados.MicrofoneMudo)
            _sons.Tocar(dados.MicrofoneMudo ? Sons.Som.Mudo : Sons.Som.Religado);
        _mudo = dados.MicrofoneMudo;

        var rosto = dados.Rosto;
        if (_anterior is not { } anterior)
        {
            // Primeiro estado depois de conectar: só registra.
            _anterior = rosto;
            _dormindo = rosto == Humor.Dormindo;
            return;
        }
        if (rosto == anterior) return;
        _anterior = rosto;

        if (Escolher(anterior, rosto, ref _dormindo) is { } som)
            _sons.Tocar(som);
    }

    public static Sons.Som? Escolher(Humor anterior, Humor rosto, ref bool dormindo)
    {
        if (rosto == Humor.Dormindo)
        {
            bool jaDormia = dormindo;
            dormindo = true;
            return jaDormia || anterior == Humor.Ouvindo ? null : Sons.Som.Dormir;
        }
        if (rosto == Humor.Ouvindo) return null; // ouvir acontece toda hora, até com barulho
        bool acordou = dormindo;
        dormindo = false;

        return rosto switch
        {
            Humor.Bravo => Sons.Som.Erro,
            Humor.Feliz => Sons.Som.Feliz,
            Humor.Animado => Sons.Som.Animado,
            Humor.Surpreso => Sons.Som.Surpreso,
            Humor.Triste => Sons.Som.Triste,
            Humor.Confuso => Sons.Som.Confuso,
            _ when acordou => Sons.Som.Acordar,
            Humor.Pensando => Sons.Som.Pensar,
            _ => null,
        };
    }
}
