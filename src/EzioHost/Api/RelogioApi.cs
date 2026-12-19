using System.Security.Cryptography;
using System.Text;
using EzioHost.Sistema;

namespace EzioHost.Api;

/// <summary>Endpoints HTTP usados pelo relógio (ESP8266).</summary>
public static class RelogioApi
{
    /// <param name="token">
    /// Se preenchido, toda chamada precisa do header X-Ezio-Token com esse valor; senão responde 401.
    /// Vazio = API aberta (compatível com o firmware atual).
    /// </param>
    /// <param name="definirMicrofoneMudo">Botão de microfone da ilha: true silencia, false religa.</param>
    public static void MapRelogioApi(this WebApplication app, string? token, MonitorSistema monitor, EstadoEzio estado,
        Func<bool, Task>? definirMicrofoneMudo = null)
    {
        var api = app.MapGroup("/api");
        api.AddEndpointFilter(async (ctx, next) =>
            TokenValido(token, ctx.HttpContext.Request.Headers["X-Ezio-Token"]) ? await next(ctx) : Results.Unauthorized());

        api.MapGet("/status", () => Results.Json(new
        {
            cpu_usage = monitor.CpuPercentual(),
            ram_free_mb = monitor.RamLivreMb(),
            uptime = DateTime.Now.ToString("HH:mm:ss"),
            interaction_active = estado.InteracaoRecente,
            current_song = Spotify.MusicaAtual()
        }));

        api.MapPost("/next", () => { WindowsNativo.ProximaMusica(); return Results.Ok(); });
        api.MapPost("/anterior", () => { WindowsNativo.MusicaAnterior(); return Results.Ok(); });
        api.MapPost("/playpause", () => { WindowsNativo.TocarPausar(); return Results.Ok(); });

        if (definirMicrofoneMudo != null)
        {
            api.MapPost("/microfone/mudo", async () => { await definirMicrofoneMudo(true); return Results.Ok(); });
            api.MapPost("/microfone/ligado", async () => { await definirMicrofoneMudo(false); return Results.Ok(); });
        }
    }

    internal static bool TokenValido(string? esperado, string? recebido)
    {
        if (string.IsNullOrWhiteSpace(esperado)) return true;
        return recebido != null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(recebido), Encoding.UTF8.GetBytes(esperado));
    }
}
