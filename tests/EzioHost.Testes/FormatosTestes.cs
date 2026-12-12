using Xunit;
using Ezio.Contratos;
using Ezio.Ilha.Estado;
using Ezio.Ilha.Visual;

namespace EzioHost.Testes;

public class FormatosTestes
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(30, "agora")]
    [InlineData(60, "há 1 min")]
    [InlineData(59 * 60 + 59, "há 59 min")]
    [InlineData(2 * 3600 + 10, "há 2 h")]
    public void Ha_quanto_tempo(int segundos, string esperado) =>
        Assert.Equal(esperado, Formatos.HaQuantoTempo(Agora.AddSeconds(-segundos), Agora));

    [Fact]
    public void Musica_tocando_mostra_o_titulo() =>
        Assert.Equal("Bohemian Rhapsody", Formatos.TextoDaMusica(new InfoMusica("Queen", "Bohemian Rhapsody", true, true)));

    [Fact]
    public void Spotify_aberto_sem_musica_esta_pausado() =>
        Assert.Equal("Pausado", Formatos.TextoDaMusica(new InfoMusica(null, null, false, true)));

    [Fact]
    public void Spotify_fechado_nao_tem_musica() =>
        Assert.Equal("Nenhuma música", Formatos.TextoDaMusica(new InfoMusica(null, null, false, false)));

    [Fact]
    public void Ram_livre_em_gigabytes_com_virgula() =>
        Assert.Equal("6,1 GB", Formatos.RamLivre(6246));

    [Fact]
    public void Nomes_dos_cartoes() =>
        Assert.Equal(["Início", "Música", "Meu PC", "Conversa", "Anotações"], Enum.GetValues<Cartao>().Select(Formatos.NomeDoCartao));

    [Fact]
    public void Fala_tem_prioridade_sobre_o_aviso_de_escuta()
    {
        Assert.Equal("“Calor.”", Formatos.TextoAoLadoDosOlhos("Calor.", Humor.Ouvindo));
        Assert.Equal("ouvindo…", Formatos.TextoAoLadoDosOlhos(null, Humor.Ouvindo));
        Assert.Null(Formatos.TextoAoLadoDosOlhos(null, Humor.Normal));
        Assert.Null(Formatos.TextoAoLadoDosOlhos(null, null));
    }
}
