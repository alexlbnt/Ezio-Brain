using System.Text;

namespace EzioHost.Servicos;

/// <summary>
/// Memória permanente do Ezio, em arquivos que o Alex pode ler e editar à mão:
/// <c>memoria.md</c> (fatos sobre ele, uma linha "- " por fato) e <c>ultima-conversa.txt</c>
/// (resumo da conversa anterior). Os dois entram no contexto de cada conversa nova.
/// </summary>
public sealed class Memoria
{
    public const int MaxFatos = 100;
    public const int MaxTamanhoFato = 300;
    /// <summary>Um pedido de esquecer que acerta mais fatos que isso é vago demais e não apaga nada.</summary>
    public const int MaxEsquecidosDeUmaVez = 3;

    private const string Cabecalho = """
        # Memória do Ezio

        Fatos que o Ezio sabe sobre você e usa nas conversas. Pode editar à mão: uma linha "- " por fato.

        """;

    private readonly string _arquivoFatos;
    private readonly string _arquivoResumo;
    private readonly object _trava = new();

    public Memoria(string pasta)
    {
        Directory.CreateDirectory(pasta);
        _arquivoFatos = Path.Combine(pasta, "memoria.md");
        _arquivoResumo = Path.Combine(pasta, "ultima-conversa.txt");
    }

    public string CaminhoFatos => _arquivoFatos;

    public IReadOnlyList<string> Fatos()
    {
        lock (_trava) return LerFatos();
    }

    public ResultadoMemoria Lembrar(string fato)
    {
        string limpo = string.Join(' ', fato.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (limpo.Length == 0) return new("Fato vazio.", false);
        if (limpo.Length > MaxTamanhoFato) return new($"Fato longo demais: resuma em até {MaxTamanhoFato} caracteres.", false);
        lock (_trava)
        {
            var fatos = LerFatos();
            if (fatos.Any(f => f.Equals(limpo, StringComparison.CurrentCultureIgnoreCase))) return new("Já estava na memória.", true);
            if (fatos.Count >= MaxFatos) return new("A memória está cheia. Peça ao Alex para escolher algo para esquecer.", false);
            if (!File.Exists(_arquivoFatos)) File.WriteAllText(_arquivoFatos, Cabecalho, Encoding.UTF8);
            File.AppendAllText(_arquivoFatos, $"- {limpo}\n", Encoding.UTF8);
            return new("Guardado na memória.", true);
        }
    }

    public ResultadoMemoria Esquecer(string trecho)
    {
        string alvo = trecho.Trim();
        if (alvo.Length < 3) return new("Trecho curto demais para saber o que esquecer.", false);
        lock (_trava)
        {
            if (!File.Exists(_arquivoFatos)) return new("Não há nada com isso na memória.", false);
            var linhas = File.ReadAllLines(_arquivoFatos, Encoding.UTF8).ToList();
            bool Casa(string l) => EhFato(l) && l.Contains(alvo, StringComparison.CurrentCultureIgnoreCase);
            var apagados = linhas.Where(Casa).Select(l => l[2..].Trim()).ToList();
            if (apagados.Count == 0) return new("Não há nada com isso na memória.", false);
            if (apagados.Count > MaxEsquecidosDeUmaVez)
                return new($"{apagados.Count} fatos contêm isso; seja mais específico. São: {string.Join(" | ", apagados)}", false);
            File.WriteAllLines(_arquivoFatos, linhas.Where(l => !Casa(l)), Encoding.UTF8);
            return new($"Esquecido: {string.Join(" | ", apagados)}", true);
        }
    }

    public (string Texto, DateTimeOffset Quando)? UltimaConversa()
    {
        lock (_trava)
        {
            if (!File.Exists(_arquivoResumo)) return null;
            var linhas = File.ReadAllLines(_arquivoResumo, Encoding.UTF8);
            if (linhas.Length < 2 || !DateTimeOffset.TryParse(linhas[0], out var quando)) return null;
            string texto = string.Join(' ', linhas.Skip(1)).Trim();
            return texto.Length == 0 ? null : (texto, quando);
        }
    }

    public void GuardarResumo(string texto, DateTimeOffset quando)
    {
        lock (_trava) File.WriteAllText(_arquivoResumo, $"{quando:O}\n{texto.Trim()}\n", Encoding.UTF8);
    }

    private List<string> LerFatos()
    {
        try
        {
            if (!File.Exists(_arquivoFatos)) return [];
            return File.ReadAllLines(_arquivoFatos, Encoding.UTF8).Where(EhFato).Select(l => l[2..].Trim()).Where(f => f.Length > 0).ToList();
        }
        catch (IOException ex)
        {
            Console.WriteLine($"[MEMORIA] Falha ao ler: {ex.Message}");
            return [];
        }
    }

    private static bool EhFato(string linha) => linha.StartsWith("- ");
}

public sealed record ResultadoMemoria(string Texto, bool Ok);
