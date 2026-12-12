using Xunit;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using Ezio.Contratos;
using EzioHost.Api;
using EzioHost.Eventos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;

namespace EzioHost.Testes;

public class EventosApiTestes : IAsyncLifetime
{
    private WebApplication _app = null!;
    private readonly BarramentoEventos _barramento = new(TimeProvider.System);

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        _app = builder.Build();
        _app.UseWebSockets();
        _app.MapEventos("segredo", _barramento);
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private Task<WebSocket> Conectar(string? token, string? origin = null)
    {
        var cliente = _app.GetTestServer().CreateWebSocketClient();
        cliente.ConfigureRequest = r =>
        {
            r.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            if (token != null) r.Headers["X-Ezio-Token"] = token;
            if (origin != null) r.Headers["Origin"] = origin;
        };
        return cliente.ConnectAsync(new Uri("ws://localhost/eventos"), CancellationToken.None);
    }

    private static async Task<Evento?> LerQuadro(WebSocket socket)
    {
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[16 * 1024];
        var res = await socket.ReceiveAsync(buffer, limite.Token);
        return SerializadorEventos.Desserializar(Encoding.UTF8.GetString(buffer, 0, res.Count));
    }

    [Fact]
    public async Task Com_token_e_header_certo_o_primeiro_quadro_e_estado()
    {
        using var socket = await Conectar("segredo");
        Assert.IsType<EventoEstado>(await LerQuadro(socket));
    }

    [Fact]
    public async Task Com_token_e_sem_header_recusa() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Conectar(null));

    [Fact]
    public async Task Com_origin_recusa() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Conectar("segredo", "http://site.exemplo"));

    [Fact]
    public async Task Publicacao_chega_ao_cliente()
    {
        using var socket = await Conectar("segredo");
        await LerQuadro(socket);

        _barramento.Publicar(new EventoRosto(Humor.Falando));

        var evento = Assert.IsType<EventoRosto>(await LerQuadro(socket));
        Assert.Equal(Humor.Falando, evento.Rosto);
    }
}
