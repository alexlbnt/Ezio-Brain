using System.Text.Json;
using Ezio.Contratos;
using Xunit;

namespace EzioHost.Testes;

public class SerializadorEventosTestes
{
    private static readonly InfoMusica Musica = new("Artista", "Titulo", true, true);

    [Fact]
    public void Fala_usa_discriminador_tipo_e_renomeia_o_tipo_da_fala()
    {
        using var doc = JsonDocument.Parse(SerializadorEventos.Serializar(new EventoFala("Oi", TipoFala.Resposta)));
        var raiz = doc.RootElement;

        Assert.Equal("fala", raiz.GetProperty("tipo").GetString());
        Assert.Equal("Oi", raiz.GetProperty("texto").GetString());
        // O campo Tipo do record colidiria com o discriminador "tipo".
        Assert.Equal("resposta", raiz.GetProperty("tipo_fala").GetString());
    }

    [Fact]
    public void Rosto_serializa_o_humor_em_snake_case()
    {
        using var doc = JsonDocument.Parse(SerializadorEventos.Serializar(new EventoRosto(Humor.Dormindo)));

        Assert.Equal("rosto", doc.RootElement.GetProperty("tipo").GetString());
        Assert.Equal("dormindo", doc.RootElement.GetProperty("rosto").GetString());
    }

    [Fact]
    public void Evento_sem_dados_ainda_carrega_o_discriminador()
    {
        using var doc = JsonDocument.Parse(SerializadorEventos.Serializar(new EventoFalaFim()));

        Assert.Equal("fala_fim", doc.RootElement.GetProperty("tipo").GetString());
    }

    [Fact]
    public void Propriedades_compostas_usam_snake_case()
    {
        using var doc = JsonDocument.Parse(SerializadorEventos.Serializar(new EventoTelemetria(10, 2048)));

        Assert.Equal(10, doc.RootElement.GetProperty("cpu_percentual").GetInt32());
        Assert.Equal(2048, doc.RootElement.GetProperty("ram_livre_mb").GetInt32());
    }

    [Fact]
    public void Ida_e_volta_de_eventos_simples()
    {
        Evento[] exemplos =
        [
            new EventoRosto(Humor.Bravo),
            new EventoComando("ezio clima", "clima"),
            new EventoFala("Oi", TipoFala.Confirmacao),
            new EventoFalaFim(),
            new EventoTelemetria(42, 1234),
            new EventoMusica(Musica),
            new EventoMusica(new InfoMusica(null, null, false, false)),
            new EventoClima("25°C"),
        ];

        foreach (var e in exemplos)
            Assert.Equal(e, SerializadorEventos.Desserializar(SerializadorEventos.Serializar(e)));
    }

    [Fact]
    public void Ida_e_volta_de_anotacoes_compara_a_lista_elemento_a_elemento()
    {
        var original = new EventoAnotacoes(["a", "b", "c"]);

        var volta = Assert.IsType<EventoAnotacoes>(
            SerializadorEventos.Desserializar(SerializadorEventos.Serializar(original)));

        Assert.Equal(original.Linhas, volta.Linhas);
    }

    [Fact]
    public void Ida_e_volta_do_estado_completo()
    {
        var quando = new DateTimeOffset(2026, 12, 11, 10, 30, 0, TimeSpan.FromHours(-3));
        var original = new EventoEstado(new EstadoCompleto(
            Humor.Ouvindo, 7, 4096, Musica, "22°C",
            new UltimaConversa("ezio clima", "Faz sol", quando),
            ["nota 1", "nota 2"]));

        var volta = Assert.IsType<EventoEstado>(
            SerializadorEventos.Desserializar(SerializadorEventos.Serializar(original)));

        Assert.Equal(original.Estado.Rosto, volta.Estado.Rosto);
        Assert.Equal(original.Estado.CpuPercentual, volta.Estado.CpuPercentual);
        Assert.Equal(original.Estado.RamLivreMb, volta.Estado.RamLivreMb);
        Assert.Equal(original.Estado.Musica, volta.Estado.Musica);
        Assert.Equal(original.Estado.Clima, volta.Estado.Clima);
        Assert.Equal(original.Estado.Conversa, volta.Estado.Conversa);
        Assert.Equal(original.Estado.Anotacoes, volta.Estado.Anotacoes);
    }

    [Fact]
    public void Tipo_desconhecido_ou_json_invalido_devolve_null()
    {
        Assert.Null(SerializadorEventos.Desserializar("""{"tipo":"inexistente"}"""));
        Assert.Null(SerializadorEventos.Desserializar("lixo"));
    }
}
