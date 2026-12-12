using System.Net.WebSockets;
using System.IO;
using System.Text;
using Ezio.Contratos;
using Ezio.Ilha.Sistema;

namespace Ezio.Ilha.Conexao;

// Cliente do canal /eventos do núcleo. Os eventos são disparados na thread de fundo de RodarAsync;
// levar para a thread da UI é responsabilidade de quem assina.
public sealed class ClienteEzio
{
    private static readonly TimeSpan EsperaPadrao = TimeSpan.FromSeconds(3);

    private readonly Uri _endereco;
    private readonly string? _token;
    private readonly TimeSpan _esperaParaReconectar;

    // A espera é parâmetro só para os testes não precisarem aguardar 3 s reais.
    public ClienteEzio(Uri endereco, string? token, TimeSpan? esperaParaReconectar = null)
    {
        _endereco = endereco;
        _token = token;
        _esperaParaReconectar = esperaParaReconectar ?? EsperaPadrao;
    }

    public event Action<Evento>? EventoRecebido;
    public event Action? Desconectado;

    public async Task RodarAsync(CancellationToken ct)
    {
        // Uma linha no log por queda, não uma a cada 3 s de tentativa: o núcleo fora do ar não pode encher o disco.
        var queda = false;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConectarELerAsync(ct, () => queda = false);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                // Qualquer falha fora do cancelamento pedido (conexão recusada, queda, timeout) é conexão perdida;
                // se o loop morresse aqui, ninguém reconectaria (a chamada é fire-and-forget).
                if (!queda)
                {
                    queda = true;
                    // Um 401 (token errado ou ausente) aparece aqui; sem o log a ilha ficaria cinza sem explicação.
                    LogIlha.Escrever($"conexão com o núcleo falhou: {e.Message}");
                }
            }
            catch (Exception)
            {
                return; // ct cancelado: desligamento, não é conexão perdida.
            }

            // Fim normal da leitura (servidor fechou) durante o desligamento também não conta como queda.
            if (ct.IsCancellationRequested)
                return;

            // Uma vez por conexão perdida, inclusive quando a própria tentativa de conectar falhou.
            AvisarDesconectado();

            try
            {
                await Task.Delay(_esperaParaReconectar, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // Um assinante que lança não pode derrubar a leitura nem o loop de reconexão.
    private void AvisarDesconectado()
    {
        try
        {
            Desconectado?.Invoke();
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"[ilha] assinante de Desconectado falhou: {e.Message}");
        }
    }

    private void AvisarEvento(Evento evento)
    {
        try
        {
            EventoRecebido?.Invoke(evento);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"[ilha] assinante de EventoRecebido falhou: {e.Message}");
        }
    }

    private async Task ConectarELerAsync(CancellationToken ct, Action aoConectar)
    {
        // ClientWebSocket não envia Origin por padrão, e o núcleo recusa quem envia.
        using var socket = new ClientWebSocket();
        if (!string.IsNullOrEmpty(_token))
            socket.Options.SetRequestHeader("X-Ezio-Token", _token);

        await socket.ConnectAsync(_endereco, ct);
        aoConectar(); // conectou: a próxima falha é uma queda nova e volta a ser registrada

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
                AvisarEvento(evento);
        }
    }
}
