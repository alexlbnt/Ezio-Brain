using System.Windows;
using Microsoft.Extensions.Configuration;

namespace Ezio.Ilha;

public partial class App : Application
{
    // Sem janela por enquanto: a janela flutuante entra na tarefa seguinte.
    // OnExplicitShutdown evita que o processo feche sozinho por não haver janela.
    public static readonly Uri EnderecoDoCanal = new("ws://localhost:5000/eventos");

    // Mesma ordem do núcleo: user-secrets primeiro, depois a variável de ambiente.
    public static string? LerToken()
    {
        var configuracao = new ConfigurationBuilder()
            .AddUserSecrets(typeof(App).Assembly, optional: true)
            .Build();
        return configuracao["Ezio:ApiToken"] ?? Environment.GetEnvironmentVariable("EZIO_API_TOKEN");
    }
}
