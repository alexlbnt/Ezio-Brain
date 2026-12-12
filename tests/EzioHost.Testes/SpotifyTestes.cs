using Ezio.Contratos;
using EzioHost.Sistema;
using Xunit;

namespace EzioHost.Testes;

public class SpotifyTestes
{
    [Fact]
    public void Titulo_com_traco_vira_artista_e_faixa()
    {
        Assert.Equal(new InfoMusica("Queen", "Bohemian Rhapsody", true, true),
            Spotify.Interpretar("Queen - Bohemian Rhapsody"));
    }

    [Fact]
    public void Divide_apenas_no_primeiro_traco()
    {
        Assert.Equal(new InfoMusica("Queen", "Bohemian Rhapsody - Remastered 2011", true, true),
            Spotify.Interpretar("Queen - Bohemian Rhapsody - Remastered 2011"));
    }

    [Theory]
    [InlineData("Spotify")]
    [InlineData("Spotify Free")]
    [InlineData("Spotify Premium")]
    public void Titulo_sem_traco_e_spotify_aberto_sem_tocar(string titulo)
    {
        Assert.Equal(new InfoMusica(null, null, false, true), Spotify.Interpretar(titulo));
    }

    [Fact]
    public void Sem_janela_e_spotify_fechado()
    {
        Assert.Equal(new InfoMusica(null, null, false, false), Spotify.Interpretar(null));
    }
}
