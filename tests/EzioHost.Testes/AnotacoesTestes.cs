using EzioHost.Servicos;
using Xunit;

namespace EzioHost.Testes;

public class AnotacoesTestes : IDisposable
{
    private readonly string _caminho = Path.Combine(Path.GetTempPath(), $"ezio_anot_{Guid.NewGuid():N}.txt");

    public void Dispose() { if (File.Exists(_caminho)) File.Delete(_caminho); }

    [Fact]
    public void Arquivo_inexistente_devolve_lista_vazia()
    {
        Assert.Empty(new Anotacoes(_caminho).UltimasLinhas(5));
    }

    [Fact]
    public void Arquivo_vazio_devolve_lista_vazia()
    {
        File.WriteAllText(_caminho, "");
        Assert.Empty(new Anotacoes(_caminho).UltimasLinhas(5));
    }

    [Fact]
    public void Devolve_as_ultimas_nao_vazias_na_ordem()
    {
        File.WriteAllText(_caminho, "um\ndois\n\ntres\nquatro\ncinco\nseis\n");
        Assert.Equal(new[] { "dois", "tres", "quatro", "cinco", "seis" },
            new Anotacoes(_caminho).UltimasLinhas(5));
    }

    [Fact]
    public void Arquivo_travado_para_leitura_devolve_lista_vazia()
    {
        File.WriteAllText(_caminho, "um\n");
        using var trava = new FileStream(_caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Empty(new Anotacoes(_caminho).UltimasLinhas(5));
    }
}
