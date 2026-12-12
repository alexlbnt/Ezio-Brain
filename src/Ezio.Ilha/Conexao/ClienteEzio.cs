using System.Net.Http;
using System.Net.WebSockets;
using System.IO;
using System.Text;
using Ezio.Contratos;

namespace Ezio.Ilha.Conexao;

// Cliente do canal /eventos do núcleo. Os eventos são disparados na thread de fundo de RodarAsync;
// levar para a thread da UI é responsabilidade de quem assina.
public sealed class ClienteEzio
{
    private static readonly TimeSpan EsperaParaReconectar = TimeSpan.FromSeconds(3);

    private readonly Uri _endereco;
    private readonly string? _token;

    public ClienteEzio(Uri endereco, string? token)
    {
        _endereco = endereco;
        _token = token;
    }

    public event Action<Evento>? EventoRecebido;
    public event Action? Desconectado;

    public async Task RodarAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConectarELerAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is WebSocketException or IOException or HttpRequestException or ObjectDisposedException)
            {
                // Falha de conexão ou queda no meio da leitura: cai para o aviso e a espera abaixo.
            }

            // Uma vez por conexão perdida, inclusive quando a própria tentativa de conectar falhou.
            Desconectado?.Invoke();

            try
            {
                await Task.Delay(EsperaParaReconectar, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ConectarELerAsync(CancellationToken ct)
    {
        // ClientWebSocket não envia Origin por padrão, e o núcleo recusa quem envia.
        using var socket = new ClientWebSocket();
        if (!string.IsNullOrEmpty(_token))
            socket.Options.SetRequestHeader("X-Ezio-Token", _token);

        await socket.ConnectAsync(_endereco, ct);

        var buffer = new byte[16 * 1024];
        using var mensagem = new MemoryStream();
        while (socket.State == WebSocketState.Open)
        {
            mensagem.SetLength(0);
            ValueWebSocketReceiveResult resultado;
            do
            {
                resultado = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (resultado.MessageType == WebSocketMessageType.Close)
                    return;
                mensagem.Write(buffer, 0, resultado.Count);
            }
            while (!resultado.EndOfMessage);

            if (resultado.MessageType != WebSocketMessageType.Text)
                continue;

            var evento = SerializadorEventos.Desserializar(Encoding.UTF8.GetString(mensagem.GetBuffer(), 0, (int)mensagem.Length));
            if (evento is not null)
                EventoRecebido?.Invoke(evento);
        }
    }
}
