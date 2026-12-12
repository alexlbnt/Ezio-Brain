namespace EzioHost.Servicos;

/// <summary>Anotações ditadas, guardadas num arquivo de texto (por padrão, na Área de Trabalho).</summary>
public sealed class Anotacoes
{
    private readonly string _caminho;

    public Anotacoes(string caminho) => _caminho = caminho;

    public string Ler() => File.Exists(_caminho) ? File.ReadAllText(_caminho) : "";

    public void Adicionar(string texto) =>
        File.AppendAllText(_caminho, $"- {texto} ({DateTime.Now:dd/MM HH:mm})\n");

    public void Limpar() => File.WriteAllText(_caminho, "");
}
