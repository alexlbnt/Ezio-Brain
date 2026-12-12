using System.Net;

namespace EzioHost.Api;

public enum ResultadoAutorizacao { Permitido, SemToken, Proibido }

// Regras de acesso do /eventos. O Origin é recusado porque navegador nenhum deve conseguir abrir
// o canal (uma página qualquer poderia ler o que o Ezio ouve e responde); a ilha não envia Origin.
public static class AutorizacaoEventos
{
    public static ResultadoAutorizacao Avaliar(string? tokenEsperado, string? tokenRecebido, bool temOrigin, IPAddress? ipRemoto)
    {
        if (temOrigin) return ResultadoAutorizacao.Proibido;

        if (!string.IsNullOrWhiteSpace(tokenEsperado))
            return RelogioApi.TokenValido(tokenEsperado, tokenRecebido)
                ? ResultadoAutorizacao.Permitido
                : ResultadoAutorizacao.SemToken;

        // Sem token a API fica aberta para o relógio, mas o canal de eventos só atende a própria máquina.
        return ipRemoto is not null && IPAddress.IsLoopback(ipRemoto)
            ? ResultadoAutorizacao.Permitido
            : ResultadoAutorizacao.Proibido;
    }
}
