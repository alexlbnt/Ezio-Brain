using System.Windows;
using System.Windows.Threading;
using Ezio.Ilha.Conexao;
using Ezio.Ilha.Estado;
using Microsoft.Extensions.Configuration;

namespace Ezio.Ilha;

public partial class App : Application
{
    // OnExplicitShutdown: a bandeja (tarefa seguinte) vai poder esconder a janela sem encerrar o processo.
    public static readonly Uri EnderecoDoCanal = new("ws://localhost:5000/eventos");

    private static readonly TimeSpan IntervaloDoTique = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource _desligando = new();
    private DispatcherTimer? _tique;

    // Mesma ordem do núcleo: user-secrets primeiro, depois a variável de ambiente.
    public static string? LerToken()
    {
        var configuracao = new ConfigurationBuilder()
            .AddUserSecrets(typeof(App).Assembly, optional: true)
            .Build();
        return configuracao["Ezio:ApiToken"] ?? Environment.GetEnvironmentVariable("EZIO_API_TOKEN");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var token = LerToken();
        var estado = new EstadoIlha(TimeProvider.System);

        var janela = new JanelaIlha(estado, new ControleMusica(token));
        // Até a bandeja ter "Sair": fechar a janela (ex.: taskkill /im Ezio.Ilha.exe, sem /f) encerra a ilha.
        janela.Closed += (_, _) => Shutdown();
        janela.Show();

        _tique = new DispatcherTimer(IntervaloDoTique, DispatcherPriority.Normal, (_, _) => estado.Tique(), Dispatcher);

        // O cliente dispara os eventos numa thread de fundo; o EstadoIlha só pode ser tocado na thread da UI.
        var cliente = new ClienteEzio(EnderecoDoCanal, token);
        cliente.EventoRecebido += evento => Dispatcher.BeginInvoke(() => estado.Aplicar(evento));
        cliente.Desconectado += () => Dispatcher.BeginInvoke(estado.AoDesconectar);
        _ = cliente.RodarAsync(_desligando.Token);

        // Ctrl+C no terminal do "dotnet run" ou fim do processo: não deixa a reconexão rodando à toa.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _desligando.Cancel();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tique?.Stop();
        _desligando.Cancel();
        base.OnExit(e);
    }
}
