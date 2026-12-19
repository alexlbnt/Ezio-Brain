using System.ComponentModel;
using System.Runtime.CompilerServices;
using Ezio.Contratos;

namespace Ezio.Ilha.Estado;

// Estado da tela, sem nada de WPF: a janela só observa e a UI chama Tique() periodicamente.
// Não é thread-safe; quem recebe eventos de outra thread deve passar pelo Dispatcher.
public sealed class EstadoIlha : INotifyPropertyChanged
{
    private static readonly TimeSpan PrazoAposFala = TimeSpan.FromSeconds(6);
    private static readonly int TotalDeCartoes = Enum.GetValues<Cartao>().Length;

    private readonly TimeProvider _relogio;
    private AcompanhamentoConversa _conversa = new();
    private bool _conectado;
    private EstadoCompleto? _dados;
    private string? _textoNaPilula;
    private Cartao _cartaoAtual;
    private bool _aberta;
    private bool _mouseDentro;
    private bool _respostaEmAndamento;
    private DateTimeOffset? _prazoParaFechar;
    private long _minutoAvisado;
    private int _nivelVoz;
    private bool _falaAtiva;

    public EstadoIlha(TimeProvider relogio)
    {
        _relogio = relogio;
        _minutoAvisado = MinutoAtual();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Conectado { get => _conectado; private set => Definir(ref _conectado, value); }

    /// null até o primeiro EventoEstado.
    public EstadoCompleto? Dados { get => _dados; private set => Definir(ref _dados, value); }

    /// Fala em andamento (resposta ou confirmação).
    /// Volume da voz captada (0 a 100) enquanto o Ezio ouve; os olhos pulsam com ele.
    public int NivelVoz { get => _nivelVoz; private set => Definir(ref _nivelVoz, value); }

    /// Entre o começo e o fim de cada fala do Ezio.
    public bool FalaAtiva { get => _falaAtiva; private set => Definir(ref _falaAtiva, value); }

    public string? TextoNaPilula { get => _textoNaPilula; private set => Definir(ref _textoNaPilula, value); }

    public Cartao CartaoAtual { get => _cartaoAtual; set => Definir(ref _cartaoAtual, value); }

    public bool Aberta => _aberta;

    /// Hora local do cartão Início e base do "há X min" da Conversa.
    public DateTimeOffset Agora => _relogio.GetLocalNow();

    public void Aplicar(Evento evento)
    {
        if (evento is EventoNivelVoz nivel)
        {
            NivelVoz = nivel.Nivel; // chega várias vezes por segundo: não reavalia o resto
            return;
        }

        if (evento is EventoEstado estado)
        {
            // Um novo estado (ex.: após reconectar) vale mais que tudo que a ilha acumulou.
            _conversa = new AcompanhamentoConversa();
            Dados = estado.Estado;
            Conectado = true;
            return;
        }

        // Sem estado inicial não há o que atualizar com "with"; o núcleo sempre manda o estado primeiro.
        if (_dados is null)
            return;

        switch (evento)
        {
            case EventoRosto e:
                Dados = _dados with { Rosto = e.Rosto };
                break;
            case EventoTelemetria e:
                Dados = _dados with { CpuPercentual = e.CpuPercentual, RamLivreMb = e.RamLivreMb };
                break;
            case EventoMicrofone e:
                Dados = _dados with { MicrofoneMudo = e.Mudo };
                break;
            case EventoMusica e:
                Dados = _dados with { Musica = e.Musica };
                break;
            case EventoClima e:
                Dados = _dados with { Clima = e.Temperatura };
                break;
            case EventoAnotacoes e:
                Dados = _dados with { Anotacoes = e.Linhas };
                break;
            case EventoComando e:
                _conversa.AoComando(e.Frase);
                break;
            case EventoFala e:
                AoFalar(e);
                break;
            case EventoFalaFim:
                AoFimDaFala();
                break;
        }

        Reavaliar();
    }

    public void AoDesconectar()
    {
        Conectado = false;
        Dados = null;
        TextoNaPilula = null;
        FalaAtiva = false;
        NivelVoz = 0;
        // Sem núcleo não há fala a esperar; evita a ilha ficar aberta para sempre.
        _respostaEmAndamento = false;
        _prazoParaFechar = null;
        Reavaliar();
    }

    public void MouseEntrou()
    {
        _mouseDentro = true;
        Reavaliar();
    }

    public void MouseSaiu()
    {
        _mouseDentro = false;
        Reavaliar();
    }

    public void ProximoCartao() => CartaoAtual = (Cartao)(((int)CartaoAtual + 1) % TotalDeCartoes);

    public void CartaoAnterior() => CartaoAtual = (Cartao)(((int)CartaoAtual + TotalDeCartoes - 1) % TotalDeCartoes);

    /// O prazo dos 6 s e a passagem do tempo não geram evento; a UI chama isto a cada ~250 ms.
    public void Tique()
    {
        // A tela só mostra minutos: avisar a cada tique redesenharia os cartões à toa.
        var minuto = MinutoAtual();
        if (minuto != _minutoAvisado)
        {
            _minutoAvisado = minuto;
            Avisar(nameof(Agora));
        }

        Reavaliar();
    }

    private long MinutoAtual() => _relogio.GetUtcNow().ToUnixTimeSeconds() / 60;

    private void AoFalar(EventoFala fala)
    {
        TextoNaPilula = fala.Texto;
        FalaAtiva = true;

        var conversa = _conversa.AoFalar(fala.Texto, fala.Tipo, _relogio.GetUtcNow());
        if (conversa is not null)
            Dados = _dados! with { Conversa = conversa };

        if (fala.Tipo is TipoFala.Resposta or TipoFala.Continuacao)
        {
            _respostaEmAndamento = true;
            _prazoParaFechar = null;
            CartaoAtual = Cartao.Conversa;
        }
    }

    private void AoFimDaFala()
    {
        TextoNaPilula = null;
        FalaAtiva = false;
        if (!_respostaEmAndamento)
            return;

        _respostaEmAndamento = false;
        _prazoParaFechar = _relogio.GetUtcNow() + PrazoAposFala;
    }

    private void Reavaliar()
    {
        var aberta = _mouseDentro
            || _respostaEmAndamento
            || (_prazoParaFechar is { } prazo && _relogio.GetUtcNow() < prazo);

        if (aberta == _aberta)
            return;

        _aberta = aberta;
        Avisar(nameof(Aberta));
    }

    private void Definir<T>(ref T campo, T valor, [CallerMemberName] string? nome = null)
    {
        if (EqualityComparer<T>.Default.Equals(campo, valor))
            return;

        campo = valor;
        Avisar(nome);
    }

    private void Avisar(string? nome) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nome));
}
