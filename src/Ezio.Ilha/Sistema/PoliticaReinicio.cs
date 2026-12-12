namespace Ezio.Ilha.Sistema;

// Um núcleo que cai logo ao subir (porta ocupada, configuração quebrada) não pode virar um laço
// de reinícios: no máximo N tentativas dentro da janela; depois a ilha desiste e os olhos apagam.
public sealed class PoliticaReinicio
{
    private readonly TimeProvider _relogio;
    private readonly int _maximo;
    private readonly TimeSpan _janela;
    private readonly Queue<DateTimeOffset> _tentativas = new();
    private readonly Lock _trava = new();

    public PoliticaReinicio(TimeProvider relogio, int maximo = 3, TimeSpan? janela = null)
    {
        _relogio = relogio;
        _maximo = maximo;
        _janela = janela ?? TimeSpan.FromMinutes(1);
    }

    /// Registra a tentativa quando devolve true.
    public bool PodeReiniciar()
    {
        lock (_trava)
        {
            var agora = _relogio.GetUtcNow();
            while (_tentativas.Count > 0 && agora - _tentativas.Peek() >= _janela)
                _tentativas.Dequeue();

            if (_tentativas.Count >= _maximo)
                return false;

            _tentativas.Enqueue(agora);
            return true;
        }
    }
}
