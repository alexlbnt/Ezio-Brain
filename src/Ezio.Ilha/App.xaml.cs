using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using Ezio.Ilha.Conexao;
using Ezio.Ilha.Estado;
using Ezio.Ilha.Sistema;
using Microsoft.Extensions.Configuration;

namespace Ezio.Ilha;

public partial class App : Application
{
    // OnExplicitShutdown: esconder a janela pela bandeja ou na tela cheia não pode encerrar o processo.
    public static readonly Uri EnderecoDoCanal = new("ws://localhost:5000/eventos");

    private static readonly Uri EnderecoDoStatus = new("http://localhost:5000/api/status");
    private static readonly TimeSpan IntervaloDoTique = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IntervaloDaTelaCheia = TimeSpan.FromSeconds(1);
    private const string NomeDaInstancia = @"Local\Ezio.Ilha";

    // Curto de propósito: é só para saber se já tem núcleo na porta antes de iniciar outro.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(1) };

    private readonly CancellationTokenSource _desligando = new();
    private Mutex? _instancia;
    private Bandeja? _bandeja;
    private SonsDoRosto? _sonsDoRosto; // guardado para não ser coletado
    private GerenciadorNucleo? _nucleo;
    private JanelaIlha? _janela;
    private DispatcherTimer? _tique;
    private DispatcherTimer? _vigiaTelaCheia;
    private bool _escondidaPelaBandeja;
    private bool _telaCheia;
    private bool _saindo;

    // Mesma ordem do núcleo: user-secrets primeiro, depois as variáveis de ambiente (Ezio__ApiToken é a
    // forma do configurador do .NET; EZIO_API_TOKEN é a forma curta).
    public static string? LerToken()
    {
        var configuracao = new ConfigurationBuilder()
            .AddUserSecrets(typeof(App).Assembly, optional: true)
            .Build();
        return configuracao["Ezio:ApiToken"]
            ?? Environment.GetEnvironmentVariable("Ezio__ApiToken")
            ?? Environment.GetEnvironmentVariable("EZIO_API_TOKEN");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegistrarErros();

        // Duas ilhas seriam dois ícones na bandeja e duas brigando pelo núcleo: a segunda sai
        // antes de criar qualquer coisa.
        _instancia = new Mutex(initiallyOwned: true, NomeDaInstancia, out var primeira);
        if (!primeira)
        {
            _instancia.Dispose();
            _instancia = null;
            Shutdown();
            return;
        }

        var token = LerToken();

        // Sair adiado: descartar o menu/ícone de dentro do próprio clique deixaria o menu morrer pela metade.
        var estado = new EstadoIlha(TimeProvider.System);
        var api = new ControleMusica(token);
        var microfone = new ControleMicrofone(api, estado);
        var sons = new Sons();
        _sonsDoRosto = new SonsDoRosto(sons, estado);
        _bandeja = new Bandeja(new InicioComWindows(Environment.ProcessPath!), sons, microfone, AlternarPelaBandeja,
            () => Dispatcher.BeginInvoke(Sair));

        _nucleo = new GerenciadorNucleo(AppContext.BaseDirectory, () => NucleoNoArAsync(token),
            new PoliticaReinicio(TimeProvider.System));
        // Sem esperar: a janela aparece já com os olhos cinza e acende quando o núcleo subir.
        RegistrarFalha(_nucleo.GarantirNoArAsync(), "garantir o núcleo no ar");


        _janela = new JanelaIlha(estado, api, microfone);
        // Fechar a janela (ex.: taskkill /im Ezio.Ilha.exe, sem /f) equivale ao "Sair" da bandeja.
        _janela.Closed += (_, _) => Sair();
        _janela.Show();

        _tique = new DispatcherTimer(IntervaloDoTique, DispatcherPriority.Normal, (_, _) => estado.Tique(), Dispatcher);

        var detector = new DetectorTelaCheia();
        _vigiaTelaCheia = new DispatcherTimer(IntervaloDaTelaCheia, DispatcherPriority.Background, (_, _) =>
        {
            _telaCheia = detector.EstaEmTelaCheia();
            AtualizarVisibilidade();
        }, Dispatcher);

        // O cliente dispara os eventos numa thread de fundo; o EstadoIlha só pode ser tocado na thread da UI.
        var cliente = new ClienteEzio(EnderecoDoCanal, token);
        cliente.EventoRecebido += evento => Dispatcher.BeginInvoke(() => estado.Aplicar(evento));
        cliente.Desconectado += () => Dispatcher.BeginInvoke(estado.AoDesconectar);
        RegistrarFalha(cliente.RodarAsync(_desligando.Token), "cliente do canal");

        // Ctrl+C no terminal do "dotnet run" ou fim do processo: não deixa a reconexão rodando à toa.
        AppDomain.CurrentDomain.ProcessExit += AoTerminarProcesso;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tique?.Stop();
        _vigiaTelaCheia?.Stop();

        AppDomain.CurrentDomain.ProcessExit -= AoTerminarProcesso;
        _desligando.Cancel();
        _desligando.Dispose();

        // Logoff ou desligamento também passam por aqui: o núcleo que a ilha iniciou vai junto.
        _nucleo?.Dispose();
        _bandeja?.Dispose();

        if (_instancia is not null)
        {
            _instancia.ReleaseMutex();
            _instancia.Dispose();
        }

        base.OnExit(e);
    }

    private void AoTerminarProcesso(object? sender, EventArgs e) => _desligando.Cancel();

    private void AlternarPelaBandeja()
    {
        _escondidaPelaBandeja = !_escondidaPelaBandeja;
        AtualizarVisibilidade();
    }

    private void AtualizarVisibilidade()
    {
        if (_janela is null || _saindo)
            return;

        var visivel = VisibilidadeIlha.Visivel(_escondidaPelaBandeja, _telaCheia);
        if (visivel && !_janela.IsVisible)
            _janela.Show();
        else if (!visivel && _janela.IsVisible)
            _janela.Hide();
    }

    private void Sair()
    {
        if (_saindo)
            return;
        _saindo = true;

        _nucleo?.Encerrar();
        _bandeja?.Dispose();
        _bandeja = null;
        Shutdown();
    }

    // Sucesso ou 401 (token errado ou ausente) contam como "no ar": em ambos tem um núcleo na porta.
    // Estourar o prazo é ambíguo: o primeiro /api/status de um núcleo recém-aberto passa de 1 s, mas
    // no Windows uma porta sem ninguém também demora ~2 s para recusar. Quem desempata é a lista de
    // portas ouvindo: com alguém na 5000, iniciar outro núcleo só daria briga pela porta.
    private static async Task<bool> NucleoNoArAsync(string? token)
    {
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, EnderecoDoStatus);
            if (!string.IsNullOrEmpty(token))
                pedido.Headers.Add("X-Ezio-Token", token);

            using var resposta = await Http.SendAsync(pedido).ConfigureAwait(false);
            return resposta.IsSuccessStatusCode || resposta.StatusCode == HttpStatusCode.Unauthorized;
        }
        catch (TaskCanceledException)
        {
            return AlguemOuvindoNaPorta(EnderecoDoStatus.Port);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool AlguemOuvindoNaPorta(int porta) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(ponto => ponto.Port == porta);

    // Sem console, um erro que escapa sumiria; vai para o log da ilha. Erros da interface são
    // marcados como tratados: perder um clique é melhor que perder a ilha.
    private void RegistrarErros()
    {
        DispatcherUnhandledException += (_, a) =>
        {
            LogIlha.Erro("interface", a.Exception);
            a.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            LogIlha.Erro("tarefa não observada", a.Exception);
            a.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
            LogIlha.Escrever($"ERRO fatal: {a.ExceptionObject}");
    }

    private static void RegistrarFalha(Task tarefa, string onde) =>
        tarefa.ContinueWith(t => LogIlha.Erro(onde, t.Exception!), CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
}
