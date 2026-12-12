namespace Ezio.Contratos;

// Regra única de "última conversa": o núcleo (barramento) e a ilha usam a mesma classe
// para que a frase ouvida e a resposta falada nunca sejam pareadas de formas diferentes.
public sealed class AcompanhamentoConversa
{
    private string? _frasePendente;

    public void AoComando(string frase) => _frasePendente = frase;

    /// Resposta → nova UltimaConversa (frase pendente ou null; limpa a pendente). Confirmacao → null (nada muda).
    public UltimaConversa? AoFalar(string texto, TipoFala tipo, DateTimeOffset quando)
    {
        if (tipo != TipoFala.Resposta)
            return null;

        var conversa = new UltimaConversa(_frasePendente, texto, quando);
        _frasePendente = null;
        return conversa;
    }
}
