using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Ezio.Contratos;

namespace Ezio.Ilha.Visual;

// Os olhos de pixel do OLED do relógio (rosto-da-ilha.html, opção A): blocos azuis com brilho e bordas retas.
public partial class Olhos : UserControl
{
    public static readonly DependencyProperty HumorProperty = DependencyProperty.Register(
        nameof(Humor), typeof(Humor), typeof(Olhos), new PropertyMetadata(Humor.Normal, AoMudar));

    public static readonly DependencyProperty ConectadoProperty = DependencyProperty.Register(
        nameof(Conectado), typeof(bool), typeof(Olhos), new PropertyMetadata(false, AoMudar));

    private static readonly Brush Azul = Congelar(new SolidColorBrush(Color.FromRgb(0x7d, 0xd3, 0xfc)));
    private static readonly Brush Cinza = Congelar(new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69)));
    private static readonly Effect Brilho = Congelar(new DropShadowEffect
    {
        Color = Color.FromRgb(0x7d, 0xd3, 0xfc),
        ShadowDepth = 0,
        BlurRadius = 6,
    });

    private static readonly TimeSpan DuracaoDaPiscada = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan PassoDoPensar = TimeSpan.FromMilliseconds(400);
    private const double DesvioDoPensar = 3;
    private const double AlturaDoTracinho = 2;
    // Fração da altura que o topo do olho bravo desce do lado de dentro.
    private const double InclinacaoDoBravo = 0.3;

    private readonly DispatcherTimer _piscar = new();
    private readonly DispatcherTimer _pensar = new() { Interval = PassoDoPensar };
    private bool _olhosFechados;

    public Olhos()
    {
        InitializeComponent();
        _piscar.Tick += (_, _) => AlternarPiscada();
        _pensar.Tick += (_, _) => Olhar.X = Olhar.X < 0 ? DesvioDoPensar : -DesvioDoPensar;
        // Timers parados enquanto o controle não está na tela, para não segurar a janela viva.
        Loaded += (_, _) => Atualizar();
        Unloaded += (_, _) => { _piscar.Stop(); _pensar.Stop(); };
    }

    public Humor Humor
    {
        get => (Humor)GetValue(HumorProperty);
        set => SetValue(HumorProperty, value);
    }

    /// Desconectado = olhos cinza, sem brilho nem animação.
    public bool Conectado
    {
        get => (bool)GetValue(ConectadoProperty);
        set => SetValue(ConectadoProperty, value);
    }

    private static void AoMudar(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Olhos)d).Atualizar();

    private Humor HumorVisivel => Conectado ? Humor : Humor.Normal;

    private bool Pisca => Conectado && HumorVisivel is Humor.Normal or Humor.Falando;

    private void Atualizar()
    {
        AjustarAnimacoes();
        Desenhar();
    }

    private void AjustarAnimacoes()
    {
        if (Pisca && IsLoaded)
        {
            if (!_piscar.IsEnabled)
                AgendarProximaPiscada();
        }
        else
        {
            _piscar.Stop();
            _olhosFechados = false;
        }

        if (Conectado && HumorVisivel == Humor.Pensando && IsLoaded)
        {
            if (!_pensar.IsEnabled)
            {
                Olhar.X = -DesvioDoPensar;
                _pensar.Start();
            }
        }
        else
        {
            _pensar.Stop();
            Olhar.X = 0;
        }
    }

    private void AgendarProximaPiscada()
    {
        _piscar.Interval = TimeSpan.FromMilliseconds(Random.Shared.Next(4000, 7001));
        _piscar.Start();
    }

    private void AlternarPiscada()
    {
        _olhosFechados = !_olhosFechados;
        if (_olhosFechados)
            _piscar.Interval = DuracaoDaPiscada;
        else
            AgendarProximaPiscada();
        Desenhar();
    }

    private void Desenhar()
    {
        var (largura, altura) = HumorVisivel switch
        {
            Humor.Dormindo => (12.0, AlturaDoTracinho),
            Humor.Ouvindo => (14.0, 11.0),
            _ => (12.0, 9.0),
        };
        if (_olhosFechados)
            altura = AlturaDoTracinho;

        var bravo = HumorVisivel == Humor.Bravo;
        DesenharOlho(OlhoEsquerdo, largura, altura, bravo ? TopoInclinado(largura, altura, dentroADireita: true) : null);
        DesenharOlho(OlhoDireito, largura, altura, bravo ? TopoInclinado(largura, altura, dentroADireita: false) : null);
    }

    private void DesenharOlho(System.Windows.Shapes.Rectangle olho, double largura, double altura, Geometry? recorte)
    {
        olho.Width = largura;
        olho.Height = altura;
        olho.Fill = Conectado ? Azul : Cinza;
        olho.Effect = Conectado ? Brilho : null;
        olho.Clip = recorte;
    }

    // Bravo: o topo desce em direção ao nariz, espelhado entre os dois olhos.
    private static Geometry TopoInclinado(double largura, double altura, bool dentroADireita)
    {
        var queda = altura * InclinacaoDoBravo;
        var (alturaEsquerda, alturaDireita) = dentroADireita ? (0.0, queda) : (queda, 0.0);
        var figura = new PathFigure(new Point(0, alturaEsquerda),
        [
            new LineSegment(new Point(largura, alturaDireita), false),
            new LineSegment(new Point(largura, altura), false),
            new LineSegment(new Point(0, altura), false),
        ], closed: true);
        return Congelar(new PathGeometry([figura]));
    }

    private static T Congelar<T>(T objeto) where T : Freezable
    {
        objeto.Freeze();
        return objeto;
    }
}
