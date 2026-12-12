namespace EzioHost.Servicos;

/// <summary>Anotações ditadas, guardadas num arquivo de texto (por padrão, na Área de Trabalho).</summary>
public sealed class Anotacoes
{
    private readonly string _caminho;

    public Anotacoes(string caminho) => _caminho = caminho;

    public string Ler() => File.Exists(_caminho) ? File.ReadAllText(_caminho) : "";

    /// <summary>Últimas linhas não vazias, na ordem do arquivo. Arquivo ausente ou em uso → lista vazia.</summary>
    public IReadOnlyList<string> UltimasLinhas(int quantidade)
    {
        try
        {
            if (!File.Exists(_caminho)) return [];
            // Compartilha escrita: o Adicionar pode estar gravando enquanto o coletor lê.
            using var fluxo = new FileStream(_caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var leitor = new StreamReader(fluxo);
            return leitor.ReadToEnd()
                .Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .TakeLast(quantidade)
                .ToList();
        }
        catch (IOException) { return []; } // arquivo travado no meio da escrita: tenta de novo na próxima volta
    }

    public void Adicionar(string texto) =>
        File.AppendAllText(_caminho, $"- {texto} ({DateTime.Now:dd/MM HH:mm})\n");

    public void Limpar() => File.WriteAllText(_caminho, "");
}
