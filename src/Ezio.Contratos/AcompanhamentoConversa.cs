namespace Ezio.Contratos;

// Regra única de "última conversa": o núcleo (barramento) e a ilha usam a mesma classe
// para que a frase ouvida e a resposta falada nunca sejam pareadas de formas diferentes.
public sealed class AcompanhamentoConversa
{
    private string? _frasePendente;
    private UltimaConversa? _ultima;

    public void AoComando(string frase) => _frasePendente = frase;

    /// Resposta → nova UltimaConversa (frase pendente ou null; limpa a pendente).
    /// Continuacao → a última conversa com o texto acrescentado à resposta. Confirmacao → null (nada muda).
    public UltimaConversa? AoFalar(string texto, TipoFala tipo, DateTimeOffset quando)
    {
        switch (tipo)
        {
            case TipoFala.Resposta:
                _ultima = new UltimaConversa(_frasePendente, texto, quando);
                _frasePendente = null;
                return _ultima;
            case TipoFala.Continuacao:
                _ultima = _ultima is null
                    ? new UltimaConversa(null, texto, quando)
                    : _ultima with { Resposta = $"{_ultima.Resposta} {texto}" };
                return _ultima;
            default:
                return null;
        }
    }
}
