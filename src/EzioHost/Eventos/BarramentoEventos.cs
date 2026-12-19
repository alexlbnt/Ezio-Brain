using System.Threading.Channels;
using Ezio.Contratos;

namespace EzioHost.Eventos;

// Guarda o estado completo do Ezio e distribui cada evento às assinaturas (clientes WebSocket).
// Publicar nunca espera ninguém: cliente que não acompanha é derrubado e se reconecta.
public sealed class BarramentoEventos
{
    private const int CapacidadePorAssinatura = 64;

    private readonly TimeProvider _relogio;
    // Um único lock cobre estado e lista de assinaturas, para que o snapshot entregue ao
    // assinar e o fluxo seguinte não percam nem dupliquem eventos. Nada de await dentro dele.
    private readonly object _trava = new();
    private readonly List<AssinaturaEventos> _assinaturas = [];
    private readonly AcompanhamentoConversa _conversa = new();
    private EstadoCompleto _estado = new(
        Humor.Normal, 0, 0, new InfoMusica(null, null, false, false), null, null, []);

    public BarramentoEventos(TimeProvider relogio) => _relogio = relogio;

    public EstadoCompleto Estado
    {
        get { lock (_trava) return _estado; }
    }

    public void Publicar(Evento evento)
    {
        lock (_trava)
        {
            AplicarAoEstado(evento);

            for (var i = _assinaturas.Count - 1; i >= 0; i--)
            {
                var assinatura = _assinaturas[i];
                // TryWrite não bloqueia: fila cheia significa cliente lento, então ele cai.
                if (!assinatura.Escritor.TryWrite(evento))
                {
                    assinatura.Escritor.TryComplete();
                    _assinaturas.RemoveAt(i);
                }
            }
        }
    }

    public AssinaturaEventos Assinar()
    {
        lock (_trava)
        {
            var assinatura = new AssinaturaEventos(this, CapacidadePorAssinatura);
            // Canal recém-criado e vazio: o TryWrite do snapshot não pode falhar.
            assinatura.Escritor.TryWrite(new EventoEstado(_estado));
            _assinaturas.Add(assinatura);
            return assinatura;
        }
    }

    internal void Remover(AssinaturaEventos assinatura)
    {
        lock (_trava)
            _assinaturas.Remove(assinatura);
        assinatura.Escritor.TryComplete();
    }

    private void AplicarAoEstado(Evento evento)
    {
        switch (evento)
        {
            case EventoRosto e:
                _estado = _estado with { Rosto = e.Rosto };
                break;
            case EventoTelemetria e:
                _estado = _estado with { CpuPercentual = e.CpuPercentual, RamLivreMb = e.RamLivreMb };
                break;
            case EventoMicrofone e:
                _estado = _estado with { MicrofoneMudo = e.Mudo };
                break;
            case EventoMusica e:
                _estado = _estado with { Musica = e.Musica };
                break;
            case EventoClima e:
                _estado = _estado with { Clima = e.Temperatura };
                break;
            case EventoAnotacoes e:
                _estado = _estado with { Anotacoes = e.Linhas };
                break;
            case EventoComando e:
                _conversa.AoComando(e.Frase);
                break;
            case EventoFala e:
                var conversa = _conversa.AoFalar(e.Texto, e.Tipo, _relogio.GetUtcNow());
                if (conversa is not null)
                    _estado = _estado with { Conversa = conversa };
                break;
        }
    }
}

public sealed class AssinaturaEventos : IDisposable
{
    private readonly BarramentoEventos _barramento;
    private readonly Channel<Evento> _canal;

    internal AssinaturaEventos(BarramentoEventos barramento, int capacidade)
    {
        _barramento = barramento;
        _canal = Channel.CreateBounded<Evento>(new BoundedChannelOptions(capacidade)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait, // o TryWrite recusa em vez de descartar
        });
    }

    // Completado quando o cliente é derrubado ou a assinatura é descartada.
    public ChannelReader<Evento> Leitor => _canal.Reader;

    internal ChannelWriter<Evento> Escritor => _canal.Writer;

    public void Dispose() => _barramento.Remover(this);
}
