using Xunit;
using System.Net;
using EzioHost.Api;

namespace EzioHost.Testes;

public class AutorizacaoEventosTestes
{
    private static readonly IPAddress Lan = IPAddress.Parse("192.168.0.5");

    [Fact]
    public void Token_valido_de_outro_ip_e_permitido() =>
        Assert.Equal(ResultadoAutorizacao.Permitido, AutorizacaoEventos.Avaliar("s", "s", false, Lan));

    [Fact]
    public void Token_ausente_e_sem_token() =>
        Assert.Equal(ResultadoAutorizacao.SemToken, AutorizacaoEventos.Avaliar("s", null, false, IPAddress.Loopback));

    [Fact]
    public void Origin_e_proibido_mesmo_com_token_valido() =>
        Assert.Equal(ResultadoAutorizacao.Proibido, AutorizacaoEventos.Avaliar("s", "s", true, IPAddress.Loopback));

    [Fact]
    public void Sem_token_configurado_loopback_ipv4_e_permitido() =>
        Assert.Equal(ResultadoAutorizacao.Permitido, AutorizacaoEventos.Avaliar(null, null, false, IPAddress.Loopback));

    [Fact]
    public void Sem_token_configurado_loopback_ipv6_e_permitido() =>
        Assert.Equal(ResultadoAutorizacao.Permitido, AutorizacaoEventos.Avaliar(null, null, false, IPAddress.IPv6Loopback));

    [Fact]
    public void Sem_token_configurado_ip_da_rede_e_proibido() =>
        Assert.Equal(ResultadoAutorizacao.Proibido, AutorizacaoEventos.Avaliar(null, null, false, Lan));

    [Fact]
    public void Sem_token_configurado_ip_nulo_e_proibido() =>
        Assert.Equal(ResultadoAutorizacao.Proibido, AutorizacaoEventos.Avaliar(null, null, false, null));
}
