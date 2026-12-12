using System.Net.WebSockets;
using System.Text;
using Ezio.Contratos;
using EzioHost.Eventos;

namespace EzioHost.Api;

/// <summary>Canal WebSocket por onde a ilha acompanha o Ezio.</summary>
public static class EventosApi
{
    public static void MapEventos(this WebApplication app, string? token, BarramentoEventos barramento)
    {
        app.Map("/eventos", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var resultado = AutorizacaoEventos.Avaliar(
                token,
                ctx.Request.Headers["X-Ezio-Token"],
                ctx.Request.Headers.ContainsKey("Origin"),
                ctx.Connection.RemoteIpAddress);
            if (resultado != ResultadoAutorizacao.Permitido)
            {
                ctx.Response.StatusCode = resultado == ResultadoAutorizacao.SemToken
                    ? StatusCodes.Status401Unauthorized
                    : StatusCodes.Status403Forbidden;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var assinatura = barramento.Assinar();
            using var encerrar = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);

            // Ignora o que o cliente manda; ler serve para perceber o fechamento.
            var leitura = LerAteFechar(socket, encerrar.Token);
            var envio = EnviarEventos(socket, assinatura, encerrar.Token);

            // Quando um lado termina, o outro é cancelado: não sobra tarefa pendurada.
            await Task.WhenAny(leitura, envio);
            encerrar.Cancel();
            try { await Task.WhenAll(leitura, envio); } catch (OperationCanceledException) { } catch (WebSocketException) { } catch (IOException) { }

            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); }
                catch (WebSocketException) { }
            }
        });
    }

    private static async Task LerAteFechar(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[256];
        while (!ct.IsCancellationRequested)
        {
            var r = await socket.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return;
        }
    }

    private static async Task EnviarEventos(WebSocket socket, AssinaturaEventos assinatura, CancellationToken ct)
    {
        // Termina quando o leitor completa (assinatura derrubada por lentidão ou descartada).
        await foreach (var evento in assinatura.Leitor.ReadAllAsync(ct))
        {
            var bytes = Encoding.UTF8.GetBytes(SerializadorEventos.Serializar(evento));
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
    }
}
