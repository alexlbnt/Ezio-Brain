using Ezio.Contratos;

namespace EzioHost.Eventos;

// Máquina de estados do rosto do Ezio. É chamada de várias threads (eventos do reconhecedor,
// Task.Run da fala, timer de 30 s), então todo o estado fica sob um lock. Publicar não bloqueia,
// por isso é seguro publicar dentro dele — e assim a ordem dos eventos segue a das transições.
public sealed class ControleRosto
{
    private static readonly TimeSpan TempoParaDormir = TimeSpan.FromMinutes(5);

    private readonly BarramentoEventos _barramento;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private Humor _atual = Humor.Normal;
    private Humor _anteriorAoOuvir = Humor.Normal;
    private DateTimeOffset _ultimaInteracao;
    // Emoção da resposta em curso: aparece enquanto ele fala e fica mais um pouco depois.
    private Humor? _emocao;
    private ITimer? _fimDaEmocao;

    /// <summary>Quanto a emoção fica no rosto depois que a fala termina.</summary>
    public static readonly TimeSpan PermanenciaDaEmocao = TimeSpan.FromSeconds(3);

    public ControleRosto(BarramentoEventos barramento, TimeProvider relogio)
    {
        _barramento = barramento;
        _relogio = relogio;
        _ultimaInteracao = relogio.GetUtcNow();
    }

    public Humor Atual
    {
        get { lock (_trava) return _atual; }
    }

    /// <summary>Acorda (Dormindo → Normal) e marca a última interação.</summary>
    public void AoComando()
    {
        lock (_trava)
        {
            _ultimaInteracao = _relogio.GetUtcNow();
            if (_atual == Humor.Dormindo) Mudar(Humor.Normal);
            // Comando durante "ouvindo": ao terminar de ouvir não se volta a dormir.
            else if (_atual == Humor.Ouvindo && _anteriorAoOuvir == Humor.Dormindo) _anteriorAoOuvir = Humor.Normal;
        }
    }

    public void AoPensar()
    {
        lock (_trava)
        {
            _emocao = null;
            Mudar(Humor.Pensando);
        }
    }

    /// <summary>A resposta que vem aí tem esta emoção (null: neutra). Se ele já está falando, muda na hora.</summary>
    public void AoSentir(Humor? emocao)
    {
        lock (_trava)
        {
            _emocao = emocao;
            _ultimaInteracao = _relogio.GetUtcNow();
            if (_atual is Humor.Falando or Humor.Feliz or Humor.Animado or Humor.Surpreso or Humor.Confuso or Humor.Triste)
                Mudar(emocao ?? Humor.Falando);
        }
    }

    public void AoErro() => Definir(Humor.Bravo);

    /// <summary>O erro é falado com cara de bravo; qualquer outro humor vira Falando.</summary>
    public void AoFalar()
    {
        lock (_trava)
        {
            _fimDaEmocao?.Dispose();
            _fimDaEmocao = null;
            if (_atual != Humor.Bravo) Mudar(_emocao ?? Humor.Falando);
        }
    }

    /// <summary>Sem emoção, volta ao normal; com emoção, ela fica um pouco (e some se nada mais acontecer).</summary>
    public void AoFimDaFala()
    {
        lock (_trava)
        {
            if (_emocao is not { } emocao || _atual != emocao)
            {
                Mudar(Humor.Normal);
                return;
            }
            _fimDaEmocao?.Dispose();
            _fimDaEmocao = _relogio.CreateTimer(_ => EncerrarEmocao(emocao), null, PermanenciaDaEmocao, Timeout.InfiniteTimeSpan);
        }
    }

    private void EncerrarEmocao(Humor emocao)
    {
        lock (_trava)
        {
            _emocao = null;
            if (_atual == emocao) Mudar(Humor.Normal);
        }
    }

    public void AoOuvir(bool ouvindo)
    {
        lock (_trava)
        {
            if (ouvindo)
            {
                if (_atual == Humor.Ouvindo) return;
                // Uma emoção que ainda estava no rosto não volta depois de ouvir.
                _anteriorAoOuvir = _atual == _emocao ? Humor.Normal : _atual;
                _emocao = null;
                Mudar(Humor.Ouvindo);
            }
            // Se outro humor tomou o lugar enquanto ouvia (pensando, falando), ele prevalece.
            else if (_atual == Humor.Ouvindo)
                Mudar(_anteriorAoOuvir);
        }
    }

    /// <summary>Chamada periodicamente: dorme após 5 min sem comando, mas só estando em repouso.</summary>
    public void Verificar()
    {
        lock (_trava)
        {
            if (_atual == Humor.Normal && _relogio.GetUtcNow() - _ultimaInteracao >= TempoParaDormir)
                Mudar(Humor.Dormindo);
        }
    }

    private void Definir(Humor humor)
    {
        lock (_trava) Mudar(humor);
    }

    // Chamar sempre com a trava já tomada.
    private void Mudar(Humor novo)
    {
        if (_atual == novo) return;
        _atual = novo;
        _barramento.Publicar(new EventoRosto(novo));
    }
}
