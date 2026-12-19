using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ezio.Ilha.Conexao;
using Ezio.Ilha.Estado;
using Ezio.Ilha.Nativo;

namespace Ezio.Ilha;

// A janela só observa o EstadoIlha: o conteúdo vem por binding; aqui ficam o tamanho animado
// da pílula, a posição no topo da tela e o repasse do mouse para o estado.
public partial class JanelaIlha : Window
{
    private const double LarguraFechada = 140;
    private const double LarguraMaximaFechada = 360;
    private const double LarguraAberta = 260;
    private const double AlturaFechada = 36;
    private const double DistanciaDoTopo = 8;
    private static readonly Duration DuracaoDaTransicao = TimeSpan.FromMilliseconds(200);

    private readonly EstadoIlha _estado;
    private readonly ControleMicrofone _microfone;
    private Size _tamanhoAlvo = new(LarguraFechada, AlturaFechada);

    public JanelaIlha(EstadoIlha estado, ControleMusica musica, ControleMicrofone microfone)
    {
        InitializeComponent();
        _estado = estado;
        _microfone = microfone;
        DataContext = estado;
        CartaoMusica.Controle = musica;

        estado.PropertyChanged += AoMudarEstado;
        SizeChanged += (_, _) => Posicionar();
        SystemParameters.StaticPropertyChanged += AoMudarParametroDoSistema;
        Closed += (_, _) =>
        {
            estado.PropertyChanged -= AoMudarEstado;
            SystemParameters.StaticPropertyChanged -= AoMudarParametroDoSistema;
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        EstiloJanela.Aplicar(this);
        Posicionar();
    }

    private void AoMudarEstado(object? sender, PropertyChangedEventArgs e)
    {
        // Dados entra porque o rosto "ouvindo" muda o texto ao lado dos olhos.
        if (e.PropertyName is nameof(EstadoIlha.Aberta) or nameof(EstadoIlha.TextoNaPilula) or nameof(EstadoIlha.Dados))
        {
            // Depois dos bindings: o tamanho é medido do conteúdo já atualizado.
            Dispatcher.BeginInvoke(AjustarTamanho, DispatcherPriority.Background);
        }
    }

    private void AjustarTamanho()
    {
        var alvo = _estado.Aberta ? TamanhoAberto() : TamanhoFechado();
        if (alvo == _tamanhoAlvo)
            return;

        _tamanhoAlvo = alvo;
        var suave = new CubicEase { EasingMode = EasingMode.EaseOut };
        Pilula.BeginAnimation(WidthProperty, new DoubleAnimation(alvo.Width, DuracaoDaTransicao) { EasingFunction = suave });
        Pilula.BeginAnimation(HeightProperty, new DoubleAnimation(alvo.Height, DuracaoDaTransicao) { EasingFunction = suave });
    }

    private Size TamanhoAberto()
    {
        ConteudoAberto.Measure(new Size(LarguraAberta, double.PositiveInfinity));
        return new Size(LarguraAberta, Math.Ceiling(ConteudoAberto.DesiredSize.Height));
    }

    // Alarga só o necessário para a fala; além do máximo, o texto termina em reticências.
    private Size TamanhoFechado()
    {
        ConteudoFechado.Measure(new Size(double.PositiveInfinity, AlturaFechada));
        var largura = Math.Clamp(Math.Ceiling(ConteudoFechado.DesiredSize.Width), LarguraFechada, LarguraMaximaFechada);
        return new Size(largura, AlturaFechada);
    }

    private void AoMudarParametroDoSistema(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea))
            Posicionar();
    }

    // Centro do topo do monitor principal; WorkArea já vem em unidades do WPF, então respeita a escala da tela.
    private void Posicionar()
    {
        var area = SystemParameters.WorkArea;
        // Width é fixa no XAML; ActualWidth ainda é 0 antes do primeiro layout.
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + DistanciaDoTopo;
    }

    private void Pilula_MouseEnter(object sender, MouseEventArgs e) => _estado.MouseEntrou();

    private void Pilula_MouseLeave(object sender, MouseEventArgs e) => _estado.MouseSaiu();

    private void Pilula_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_estado.Aberta)
            return;

        if (e.Delta < 0)
            _estado.ProximoCartao();
        else
            _estado.CartaoAnterior();
        e.Handled = true;
    }

    private void Microfone_Click(object sender, RoutedEventArgs e) => _microfone.Alternar();

    private void Ponto_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Cartao cartao })
            _estado.CartaoAtual = cartao;
    }
}
