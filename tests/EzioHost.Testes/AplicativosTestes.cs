using EzioHost.Sistema;
using Xunit;

namespace EzioHost.Testes;

public class AplicativosTestes
{
    private static readonly AppInstalado[] Apps =
    [
        new("Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"),
        new("Google Chrome", "Chrome"),
        new("Visual Studio Code", "Microsoft.VisualStudioCode"),
        new("Calculadora", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
        new("Word", "word"),
        new("WordPad", "wordpad"),
        new("Configurações", "windows.immersivecontrolpanel"),
        new("Microsoft Teams", "teams1"),
        new("Microsoft Edge", "edge"),
    ];

    [Theory]
    [InlineData("spotify", "Spotify")]
    [InlineData("o Spotify!", null)] // frase com palavras extras não é nome de app
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("vs code", "Visual Studio Code")]
    [InlineData("calculadora", "Calculadora")]
    [InlineData("word", "Word")]          // nome igual vence o "WordPad"
    [InlineData("configuracoes", "Configurações")] // sem acento
    [InlineData("teams", "Microsoft Teams")]
    public void Acha_pelo_nome_falado(string pedido, string? esperado)
    {
        Assert.Equal(esperado, Aplicativos.Buscar(pedido, Apps).Encontrado?.Nome);
    }

    [Fact]
    public void Nome_ambiguo_devolve_os_parecidos()
    {
        var busca = Aplicativos.Buscar("microsoft", Apps);

        Assert.Null(busca.Encontrado);
        Assert.Equal(["Microsoft Edge", "Microsoft Teams"], busca.Parecidos.Order());
    }

    [Fact]
    public void Nao_acha_o_que_nao_existe()
    {
        var busca = Aplicativos.Buscar("photoshop", Apps);

        Assert.Null(busca.Encontrado);
        Assert.Empty(busca.Parecidos);
    }

    [Fact]
    public void Ignora_desinstaladores_e_rele_a_lista_quando_nao_acha()
    {
        int leituras = 0;
        var lista = new List<AppInstalado> { new("Desinstalar Spotify", "x"), new("Chrome", "c") };
        var apps = new Aplicativos(() => { leituras++; return lista.ToList(); });

        Assert.Null(apps.Procurar("desinstalar spotify").Encontrado);
        lista.Add(new("Spotify", "s"));
        Assert.Equal("Spotify", apps.Procurar("spotify").Encontrado?.Nome);
        Assert.Equal(3, leituras); // 1ª leitura, releitura na falha, releitura ao procurar o novo
    }
}
