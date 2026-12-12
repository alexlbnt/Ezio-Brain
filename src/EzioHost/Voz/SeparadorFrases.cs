using System.Text;

namespace EzioHost.Voz;

/// <summary>
/// Junta os pedaços de texto que chegam em streaming e entrega frases completas, para o Ezio
/// começar a falar antes de a resposta inteira chegar. Uma frase termina em ".", "!", "?" ou "…"
/// seguido de espaço, ou numa quebra de linha. Frases muito curtas ("Ok.") esperam a próxima,
/// para não picotar a fala.
/// </summary>
public sealed class SeparadorFrases
{
    private const int TamanhoMinimo = 25;
    private readonly StringBuilder _buffer = new();

    /// <summary>Acrescenta um trecho e devolve as frases que ficaram completas (pode ser nenhuma).</summary>
    public IReadOnlyList<string> Acrescentar(string trecho)
    {
        _buffer.Append(trecho);
        var frases = new List<string>();
        int inicio = 0;
        for (int i = 0; i < _buffer.Length; i++)
        {
            char c = _buffer[i];
            bool fimDeLinha = c == '\n';
            bool pontuacaoSeguidaDeEspaco = c is '.' or '!' or '?' or '…'
                && i + 1 < _buffer.Length && char.IsWhiteSpace(_buffer[i + 1]);
            if (!fimDeLinha && !pontuacaoSeguidaDeEspaco) continue;

            string candidata = _buffer.ToString(inicio, i + 1 - inicio).Trim();
            if (candidata.Length < TamanhoMinimo && !fimDeLinha) continue; // junta com a próxima
            if (candidata.Length > 0) frases.Add(candidata);
            inicio = i + 1;
        }
        _buffer.Remove(0, inicio);
        return frases;
    }

    /// <summary>O que sobrou quando o texto acabou (null se nada).</summary>
    public string? Finalizar()
    {
        string resto = _buffer.ToString().Trim();
        _buffer.Clear();
        return resto.Length > 0 ? resto : null;
    }
}
