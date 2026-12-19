using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Ezio.Contratos;

namespace Ezio.Ilha.Visual;

// Os olhos de pixel do OLED do relógio (rosto-da-ilha.html, opção A), agora vivos: cada quadro aproxima
// a forma atual da forma da expressão (transições suaves) e soma os movimentos do momento — piscadas,
// olhadas para os lados, o olhar seguindo o mouse, o balanço com a música e o pulso com a voz.
public partial class Olhos : UserControl
{
    public static readonly DependencyProperty HumorProperty = DependencyProperty.Register(
        nameof(Humor), typeof(Humor), typeof(Olhos), new PropertyMetadata(Humor.Normal, AoMudarHumor));

    public static readonly DependencyProperty ConectadoProperty = DependencyProperty.Register(
        nameof(Conectado), typeof(bool), typeof(Olhos), new PropertyMetadata(false, AoMudarConexao));

    public static readonly DependencyProperty MusicaProperty = DependencyProperty.Register(
        nameof(Musica), typeof(bool), typeof(Olhos), new PropertyMetadata(false));

    public static readonly DependencyProperty FalandoProperty = DependencyProperty.Register(
        nameof(Falando), typeof(bool), typeof(Olhos), new PropertyMetadata(false));

    public static readonly DependencyProperty NivelVozProperty = DependencyProperty.Register(
        nameof(NivelVoz), typeof(int), typeof(Olhos), new PropertyMetadata(0));

    private static readonly Color Azul = Color.FromRgb(0x7d, 0xd3, 0xfc);
    private static readonly Color AzulClaro = Color.FromRgb(0xa5, 0xf3, 0xfc);
    private static readonly Color AzulTriste = Color.FromRgb(0x60, 0x9c, 0xc4);
    private static readonly Color Vermelho = Color.FromRgb(0xfc, 0x8a, 0x8a);
    private static readonly Color Cinza = Color.FromRgb(0x47, 0x55, 0x69);

    private const double CentroEsquerdo = 9, CentroDireito = 31, CentroVertical = 8;
    private const double AlturaMinima = 2;

    // Forma de um olho: tamanho, inclinação do topo (+ bravo, para dentro; - triste, para fora),
    // sorriso (0 a 1: a base vira um arco, o "^" de olho feliz) e deslocamento vertical próprio.
    private record struct Forma(double Largura, double Altura, double Inclinacao, double Sorriso, double Y)
    {
        public Forma Rumo(Forma alvo, double k) => new(
            Largura + (alvo.Largura - Largura) * k,
            Altura + (alvo.Altura - Altura) * k,
            Inclinacao + (alvo.Inclinacao - Inclinacao) * k,
            Sorriso + (alvo.Sorriso - Sorriso) * k,
            Y + (alvo.Y - Y) * k);
    }

    private static readonly Forma Padrao = new(12, 9, 0, 0, 0);

    private readonly SolidColorBrush _cor = new(Cinza);
    private readonly DropShadowEffect _brilho = new() { Color = Azul, ShadowDepth = 0, BlurRadius = 6 };
    private Forma _esquerdo = Padrao, _direito = Padrao;
    private double _olharX, _olharY, _opacidade = 1;
    private double _r = Azul.R, _g = Azul.G, _b = Azul.B; // cor atual, em double para a transição não travar no arredondamento
    private TimeSpan _ultimoQuadro;
    private double _t;
    private bool _animando;

    // Piscada: quando começa a próxima e se a de agora é dupla.
    private double _proximaPiscada = 3, _inicioPiscada = -10;
    private bool _piscadaDupla;
    // Olhadas espontâneas para os lados.
    private double _proximaOlhada = 5, _fimOlhada;
    private double _olhadaX, _olhadaY;

    public Olhos()
    {
        InitializeComponent();
        foreach (var olho in new[] { OlhoEsquerdo, OlhoDireito })
        {
            olho.Fill = _cor;
            olho.Effect = _brilho;
        }
        Loaded += (_, _) => AjustarAnimacao();
        Unloaded += (_, _) => PararAnimacao();
        IsVisibleChanged += (_, _) => AjustarAnimacao();
    }

    public Humor Humor { get => (Humor)GetValue(HumorProperty); set => SetValue(HumorProperty, value); }

    /// Desconectado = olhos cinza e parados.
    public bool Conectado { get => (bool)GetValue(ConectadoProperty); set => SetValue(ConectadoProperty, value); }

    /// Música tocando: em repouso, os olhos balançam no ritmo.
    public bool Musica { get => (bool)GetValue(MusicaProperty); set => SetValue(MusicaProperty, value); }

    /// O Ezio está falando agora: os olhos pulsam de leve, com a expressão que estiverem.
    public bool Falando { get => (bool)GetValue(FalandoProperty); set => SetValue(FalandoProperty, value); }

    /// Volume da voz captada (0 a 100) enquanto ele ouve.
    public int NivelVoz { get => (int)GetValue(NivelVozProperty); set => SetValue(NivelVozProperty, value); }

    private Humor HumorVisivel => Conectado ? Humor : Humor.Normal;

    private static void AoMudarConexao(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((Olhos)d).AjustarAnimacao();

    // Algumas expressões entram com um "susto": o olho cresce além da conta e assenta.
    private static void AoMudarHumor(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var olhos = (Olhos)d;
        var antes = (Humor)e.OldValue;
        var agora = (Humor)e.NewValue;
        if (agora is Humor.Surpreso or Humor.Feliz or Humor.Animado || (antes == Humor.Dormindo && agora != Humor.Ouvindo))
        {
            olhos._esquerdo = olhos._esquerdo with { Altura = olhos._esquerdo.Altura * 1.4 + 2 };
            olhos._direito = olhos._direito with { Altura = olhos._direito.Altura * 1.4 + 2 };
        }
        olhos.AjustarAnimacao();
    }

    private void AjustarAnimacao()
    {
        if (IsLoaded && IsVisible)
        {
            if (!_animando)
            {
                _animando = true;
                _ultimoQuadro = TimeSpan.Zero;
                CompositionTarget.Rendering += Quadro;
            }
        }
        else PararAnimacao();
        if (!Conectado) Desenhar();
    }

    private void PararAnimacao()
    {
        if (!_animando) return;
        _animando = false;
        CompositionTarget.Rendering -= Quadro;
    }

    private void Quadro(object? sender, EventArgs e)
    {
        var agora = ((RenderingEventArgs)e).RenderingTime;
        if (agora == _ultimoQuadro) return; // o WPF pode chamar duas vezes no mesmo quadro
        double dt = _ultimoQuadro == TimeSpan.Zero ? 1 / 60.0 : Math.Min((agora - _ultimoQuadro).TotalSeconds, 0.1);
        _ultimoQuadro = agora;
        _t += dt;

        if (!Conectado)
        {
            // Parado e cinza: assenta na forma padrão e para de gastar quadros.
            _esquerdo = _direito = Padrao;
            _olharX = _olharY = 0;
            _opacidade = 1;
            Desenhar();
            PararAnimacao();
            return;
        }

        Avancar(dt);
        Desenhar();
    }

    private void Avancar(double dt)
    {
        var humor = HumorVisivel;
        double k = 1 - Math.Exp(-dt * 16);       // transição de forma: rápida, sem saltos
        double kOlhar = 1 - Math.Exp(-dt * 9);   // o olhar anda um pouco mais devagar

        var (alvoE, alvoD) = FormasDe(humor);
        _esquerdo = _esquerdo.Rumo(alvoE, k);
        _direito = _direito.Rumo(alvoD, k);

        var (olharX, olharY) = OlharDe(humor);
        _olharX += (olharX - _olharX) * kOlhar;
        _olharY += (olharY - _olharY) * kOlhar;

        double opacidade = humor switch
        {
            Humor.Dormindo => 0.45 + 0.35 * (0.5 + 0.5 * Math.Sin(_t * 1.3)), // respirando
            Humor.Triste => 0.8,
            _ => 1,
        };
        _opacidade += (opacidade - _opacidade) * k;

        var corAlvo = humor switch
        {
            Humor.Bravo => Vermelho,
            Humor.Feliz or Humor.Animado or Humor.Surpreso => AzulClaro,
            Humor.Triste => AzulTriste,
            _ => Azul,
        };
        _r += (corAlvo.R - _r) * k;
        _g += (corAlvo.G - _g) * k;
        _b += (corAlvo.B - _b) * k;
        _cor.Color = Color.FromRgb((byte)Math.Round(_r), (byte)Math.Round(_g), (byte)Math.Round(_b));
        _brilho.Color = _cor.Color;
        double brilho = humor == Humor.Ouvindo ? 6 + NivelVoz / 8.0 : humor == Humor.Dormindo ? 3 : 6;
        _brilho.BlurRadius += (brilho - _brilho.BlurRadius) * k;
    }

    // A forma-alvo de cada olho na expressão de agora; falando, qualquer expressão pulsa de leve.
    private (Forma Esquerdo, Forma Direito) FormasDe(Humor humor)
    {
        var (e, d) = FormasBase(humor);
        if (!Falando || humor is Humor.Dormindo or Humor.Ouvindo or Humor.Pensando)
            return (e, d);
        double fala = 1 + 0.12 * (Math.Sin(_t * 11) + Math.Sin(_t * 17.3)) / 2;
        return (e with { Altura = e.Altura * fala }, d with { Altura = d.Altura * fala });
    }

    private (Forma Esquerdo, Forma Direito) FormasBase(Humor humor)
    {
        switch (humor)
        {
            case Humor.Dormindo:
                return Par(Padrao with { Altura = AlturaMinima, Y = 1 });
            case Humor.Ouvindo:
            {
                // Cresce com a voz; em silêncio, "respira" bem de leve.
                double voz = NivelVoz / 100.0;
                double respiro = voz < 0.05 ? 0.6 * Math.Sin(_t * 3) : 0;
                return Par(new Forma(14 + 2 * voz, 11 + 4 * voz + respiro, 0, 0, 0));
            }
            case Humor.Bravo:
                return Par(Padrao with { Inclinacao = 0.35 });
            case Humor.Feliz:
                return Par(Padrao with { Altura = 10, Sorriso = 1, Y = -0.8 * Math.Abs(Math.Sin(_t * 3)) });
            case Humor.Animado:
                return Par(new Forma(13, 11, 0, 1, -1.6 * Math.Abs(Math.Sin(_t * 5.5))));
            case Humor.Surpreso:
                return Par(new Forma(12, 13, 0, 0, -0.5));
            case Humor.Triste:
                return Par(Padrao with { Altura = 7, Inclinacao = -0.45, Y = 1 });
            case Humor.Confuso:
                // Um olho normal e o outro apertado e erguido, como uma sobrancelha levantada.
                return (Piscando(Padrao), Piscando(Padrao with { Altura = 5, Inclinacao = -0.2, Y = -2 }));
        }

        var forma = Padrao;
        if (humor == Humor.Normal && Musica)
            forma = forma with { Y = -1.2 * Math.Abs(Math.Sin(_t * Math.PI * 1.9)) };
        return Par(Piscando(forma));
    }

    private (Forma, Forma) Par(Forma forma) => (forma, forma);

    // Pisca de 3 a 6 s, às vezes duas vezes seguidas; fechado, o olho vira o tracinho.
    private Forma Piscando(Forma forma)
    {
        if (_t >= _proximaPiscada)
        {
            _inicioPiscada = _t;
            _piscadaDupla = Random.Shared.NextDouble() < 0.2;
            _proximaPiscada = _t + 3 + Random.Shared.NextDouble() * 3;
        }
        const double duracao = 0.14;
        double desde = _t - _inicioPiscada;
        if (_piscadaDupla && desde > duracao + 0.08) desde -= duracao + 0.08;
        if (desde < 0 || desde > duracao) return forma;
        double fechamento = 1 - Math.Abs(desde / duracao * 2 - 1); // 0 → 1 → 0
        return forma with { Altura = Math.Max(AlturaMinima, forma.Altura * (1 - fechamento)) };
    }

    // Para onde os olhos olham: o mouse, se estiver perto; senão, olhadas de vez em quando.
    private (double X, double Y) OlharDe(Humor humor)
    {
        switch (humor)
        {
            case Humor.Dormindo: return (0, 0);
            case Humor.Ouvindo: return (0, 0);
            case Humor.Pensando: return (3 * Math.Sin(_t * 2.2), -1.5); // procurando a resposta
            case Humor.Triste: return (0, 1.5);
            case Humor.Confuso: return (1.5, 0);
        }

        if (Humor == Humor.Normal && Musica)
            return (Math.Sin(_t * Math.PI * 0.95), 0);

        if (OlharParaOMouse() is { } mouse)
            return mouse;

        if (_t >= _proximaOlhada)
        {
            _olhadaX = (Random.Shared.NextDouble() * 2 - 1) * 3;
            _olhadaY = (Random.Shared.NextDouble() * 2 - 1) * 1.2;
            _fimOlhada = _t + 0.6 + Random.Shared.NextDouble() * 0.8;
            _proximaOlhada = _t + 4 + Random.Shared.NextDouble() * 6;
        }
        return _t < _fimOlhada ? (_olhadaX, _olhadaY) : (0, 0);
    }

    private (double X, double Y)? OlharParaOMouse()
    {
        if (PresentationSource.FromVisual(this) is null || !GetCursorPos(out var cursor))
            return null;
        Point centro;
        try { centro = PointToScreen(new Point(20, CentroVertical)); }
        catch (InvalidOperationException) { return null; }
        double dx = cursor.X - centro.X, dy = cursor.Y - centro.Y;
        if (dx * dx + dy * dy > 500 * 500) return null;
        return (Math.Clamp(dx / 60, -3.5, 3.5), Math.Clamp(dy / 60, -2, 2.5));
    }

    private void Desenhar()
    {
        OlhoEsquerdo.Data = Geometria(_esquerdo, CentroEsquerdo + _olharX, dentroADireita: true);
        OlhoDireito.Data = Geometria(_direito, CentroDireito + _olharX, dentroADireita: false);
        if (!Conectado)
        {
            _cor.Color = Cinza;
            OlhoEsquerdo.Effect = OlhoDireito.Effect = null;
        }
        else if (OlhoEsquerdo.Effect is null)
            OlhoEsquerdo.Effect = OlhoDireito.Effect = _brilho;
        Opacity = Conectado ? _opacidade : 1;
    }

    private Geometry Geometria(Forma forma, double centroX, bool dentroADireita)
    {
        double largura = Math.Max(2, forma.Largura), altura = Math.Max(AlturaMinima, forma.Altura);
        double x0 = centroX - largura / 2, x1 = centroX + largura / 2;
        double meio = CentroVertical + forma.Y + _olharY;
        double y0 = meio - altura / 2, y1 = meio + altura / 2;

        // Inclinação: o topo desce do lado de dentro (bravo) ou de fora (triste), espelhado entre os olhos.
        double queda = altura * Math.Abs(forma.Inclinacao);
        bool desceDentro = forma.Inclinacao > 0;
        bool desceADireita = desceDentro == dentroADireita;
        double topoEsquerdo = y0 + (desceADireita ? 0 : queda);
        double topoDireito = y0 + (desceADireita ? queda : 0);

        var contorno = new StreamGeometry();
        using (var g = contorno.Open())
        {
            g.BeginFigure(new Point(x0, topoEsquerdo), true, true);
            g.LineTo(new Point(x1, topoDireito), false, false);
            g.LineTo(new Point(x1, y1), false, false);
            g.LineTo(new Point(x0, y1), false, false);
        }
        if (forma.Sorriso < 0.05)
            return contorno;

        // Olho feliz: um arco tira o meio da base e sobra o "^".
        var arco = new EllipseGeometry(new Point(centroX, y1 + altura * 0.1), largura * 0.42, altura * 0.72 * forma.Sorriso);
        return new CombinedGeometry(GeometryCombineMode.Exclude, contorno, arco);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PontoTela { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PontoTela ponto);
}
