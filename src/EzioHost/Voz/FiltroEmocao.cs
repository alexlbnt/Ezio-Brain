using System.Text;
using Ezio.Contratos;

namespace EzioHost.Voz;

/// <summary>
/// Tira as etiquetas de emoção ("[feliz]", "[surpreso]"...) que o Claude põe nas respostas da conversa,
/// trecho a trecho, antes de virarem fala. Cada etiqueta reconhecida avisa o rosto.
/// Qualquer "[palavra]" curta some, mesmo desconhecida: melhor perder uma do que o Ezio falar "colchete".
/// </summary>
public sealed class FiltroEmocao
{
    private const int MaxEtiqueta = 14;
    private readonly Action<Humor?> _aoSentir;
    private readonly StringBuilder _pendente = new();

    /// <param name="aoSentir">Recebe a emoção (null para "[neutro]" ou etiqueta desconhecida).</param>
    public FiltroEmocao(Action<Humor?> aoSentir) => _aoSentir = aoSentir;

    public static Humor? Emocao(string palavra) => palavra.ToLowerInvariant() switch
    {
        "feliz" or "alegre" => Humor.Feliz,
        "animado" or "empolgado" => Humor.Animado,
        "surpreso" => Humor.Surpreso,
        "confuso" or "pensativo" => Humor.Confuso,
        "triste" => Humor.Triste,
        _ => null,
    };

    /// <summary>Devolve o que pode ser falado deste trecho; um "[" ainda aberto fica guardado.</summary>
    public string Filtrar(string trecho)
    {
        var saida = new StringBuilder();
        foreach (char c in trecho)
        {
            if (_pendente.Length == 0)
            {
                if (c == '[') _pendente.Append(c);
                else saida.Append(c);
                continue;
            }

            if (c == ']')
            {
                string palavra = _pendente.ToString(1, _pendente.Length - 1);
                _pendente.Clear();
                if (palavra.Length > 0)
                    _aoSentir(Emocao(palavra));
                else
                    saida.Append("[]");
                continue;
            }

            if (char.IsLetter(c) && _pendente.Length < MaxEtiqueta)
            {
                _pendente.Append(c);
                continue;
            }

            // Não era etiqueta: devolve o que foi segurado.
            saida.Append(_pendente);
            _pendente.Clear();
            if (c == '[') _pendente.Append(c);
            else saida.Append(c);
        }
        return TirarEspacoInicial(saida);
    }

    /// <summary>Fim da resposta: um "[" que nunca fechou é texto comum.</summary>
    public string Finalizar()
    {
        string resto = _pendente.ToString();
        _pendente.Clear();
        return resto;
    }

    private bool _jaFalou;

    // "[feliz] Claro." vira "Claro.", e não " Claro.".
    private string TirarEspacoInicial(StringBuilder saida)
    {
        string texto = saida.ToString();
        if (!_jaFalou)
        {
            texto = texto.TrimStart();
            if (texto.Length > 0) _jaFalou = true;
        }
        return texto;
    }

    /// <summary>Tira todas as etiquetas de um texto inteiro (para o que não passa pelo fluxo).</summary>
    public static string Limpar(string texto)
    {
        var filtro = new FiltroEmocao(_ => { });
        return (filtro.Filtrar(texto) + filtro.Finalizar()).Replace("  ", " ").Trim();
    }
}
