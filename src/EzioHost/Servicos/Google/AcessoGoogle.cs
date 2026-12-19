using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EzioHost.Servicos.Google;

/// <summary>
/// OAuth de aplicativo de desktop: navegador + retorno em 127.0.0.1, com PKCE. O token que renova o
/// acesso fica no PC, criptografado pelo Windows (DPAPI) para o usuário atual; nunca vai para o log.
/// </summary>
public sealed class AcessoGoogle : IAcessoGoogle
{
    // O mínimo: eventos das agendas do próprio Alex e as tarefas. Nada de e-mail, contatos ou Drive.
    public static readonly string[] Escopos =
        ["https://www.googleapis.com/auth/calendar.events.owned", "https://www.googleapis.com/auth/tasks"];

    private const string UrlToken = "https://oauth2.googleapis.com/token";
    private static readonly TimeSpan EsperaPelaAutorizacao = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly string _clienteId;
    private readonly string? _clienteSegredo;
    private readonly string _arquivo;
    private readonly TimeProvider _relogio;
    private readonly Action<string> _abrirNavegador;
    private readonly SemaphoreSlim _trava = new(1, 1);
    private string? _renovacao;
    private string? _acesso;
    private DateTimeOffset _acessoVence;
    private int _conectando;

    public AcessoGoogle(HttpClient http, string clienteId, string? clienteSegredo, string pasta, TimeProvider relogio, Action<string> abrirNavegador)
    {
        (_http, _clienteId, _clienteSegredo, _relogio, _abrirNavegador) = (http, clienteId, clienteSegredo, relogio, abrirNavegador);
        _arquivo = Path.Combine(pasta, "google.dat");
        _renovacao = Carregar();
    }

    public bool Conectado => _renovacao != null;

    public async Task<bool> ConectarAsync()
    {
        if (Interlocked.Exchange(ref _conectando, 1) == 1) return false; // já há uma página aberta esperando
        try
        {
            string verificador = Base64Url(RandomNumberGenerator.GetBytes(48));
            string estado = Base64Url(RandomNumberGenerator.GetBytes(24));
            using var ouvinte = AbrirOuvinte(out string retorno);
            _abrirNavegador(UrlDeAutorizacao(_clienteId, retorno, verificador, estado));

            using var prazo = new CancellationTokenSource(EsperaPelaAutorizacao);
            string? codigo = await EsperarCodigoAsync(ouvinte, estado, prazo.Token);
            if (codigo == null) return false;

            var json = await PedirTokenAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = codigo,
                ["redirect_uri"] = retorno,
                ["code_verifier"] = verificador,
            });
            // Na tela do Google dá para desmarcar permissões: sem todas, a agenda falharia mais tarde sem explicação.
            var dados = (json.GetProperty("scope").GetString() ?? "").Split(' ');
            if (Escopos.Except(dados).Any())
            {
                Console.WriteLine("[GOOGLE] Autorização incompleta: faltou marcar Agenda ou Tarefas.");
                return false;
            }
            string renovacao = json.GetProperty("refresh_token").GetString()!;
            Guardar(renovacao);
            _renovacao = renovacao;
            GuardarAcesso(json);
            Console.WriteLine("[GOOGLE] Conta conectada.");
            return true;
        }
        catch (OperationCanceledException) { Console.WriteLine("[GOOGLE] Ninguém autorizou a tempo."); return false; }
        catch (Exception ex) { Console.WriteLine($"[GOOGLE] Não consegui conectar: {ex.Message}"); return false; }
        finally { Volatile.Write(ref _conectando, 0); }
    }

    /// <summary>Token de acesso válido, renovado quando preciso.</summary>
    public async Task<string> TokenAsync(bool renovar = false)
    {
        await _trava.WaitAsync();
        try
        {
            if (_renovacao == null) throw new FalhaGoogleException("A conta Google não está conectada.");
            if (!renovar && _acesso != null && _relogio.GetUtcNow() < _acessoVence) return _acesso;
            GuardarAcesso(await PedirTokenAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = _renovacao }));
            return _acesso!;
        }
        finally { _trava.Release(); }
    }

    public static string UrlDeAutorizacao(string clienteId, string retorno, string verificador, string estado)
    {
        string desafio = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
        var partes = new Dictionary<string, string>
        {
            ["client_id"] = clienteId,
            ["redirect_uri"] = retorno,
            ["response_type"] = "code",
            ["scope"] = string.Join(' ', Escopos),
            ["code_challenge"] = desafio,
            ["code_challenge_method"] = "S256",
            ["state"] = estado,
            ["access_type"] = "offline", // sem isso não vem o token de renovação
            ["prompt"] = "consent",
        };
        return "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join('&', partes.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
    }

    private async Task<JsonElement> PedirTokenAsync(Dictionary<string, string> campos)
    {
        campos["client_id"] = _clienteId;
        if (!string.IsNullOrWhiteSpace(_clienteSegredo)) campos["client_secret"] = _clienteSegredo;
        using var resposta = await _http.PostAsync(UrlToken, new FormUrlEncodedContent(campos));
        using var doc = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        if (resposta.IsSuccessStatusCode) return doc.RootElement.Clone();

        string erro = doc.RootElement.TryGetProperty("error", out var e) ? e.ToString() : resposta.StatusCode.ToString();
        Console.WriteLine($"[GOOGLE] Token recusado: {erro}");
        if ((erro is "invalid_grant" or "unauthorized_client") && campos["grant_type"] == "refresh_token")
        {
            // Vencida, revogada ou feita com outra chave (unauthorized_client, ao trocar o cliente): só uma nova resolve.
            _renovacao = _acesso = null;
            File.Delete(_arquivo);
            throw new FalhaGoogleException("O acesso à conta Google venceu ou foi revogado; é preciso conectar de novo.");
        }
        throw new FalhaGoogleException($"O Google recusou o acesso ({erro}).");
    }

    private void GuardarAcesso(JsonElement json)
    {
        _acesso = json.GetProperty("access_token").GetString();
        _acessoVence = _relogio.GetUtcNow().AddSeconds(json.GetProperty("expires_in").GetInt32() - 60);
    }

    private static HttpListener AbrirOuvinte(out string retorno)
    {
        var sonda = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        sonda.Start();
        int porta = ((IPEndPoint)sonda.LocalEndpoint).Port;
        sonda.Stop();
        retorno = $"http://127.0.0.1:{porta}/";
        var ouvinte = new HttpListener();
        ouvinte.Prefixes.Add(retorno);
        ouvinte.Start();
        return ouvinte;
    }

    private static async Task<string?> EsperarCodigoAsync(HttpListener ouvinte, string estado, CancellationToken cancelar)
    {
        while (true)
        {
            var pedido = await ouvinte.GetContextAsync().WaitAsync(cancelar);
            var q = pedido.Request.QueryString;
            // O navegador também pede favicon; e um retorno com outro "state" não é o desta autorização.
            bool meu = q["state"] == estado && (q["code"] != null || q["error"] != null);
            string texto = !meu ? "" : q["code"] != null
                ? "Tudo certo! Pode fechar esta página e voltar ao Ezio."
                : "Autorização cancelada. Pode fechar esta página.";
            byte[] corpo = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Ezio</title><p style=\"font:20px sans-serif;margin:3em\">{texto}</p>");
            pedido.Response.StatusCode = meu ? 200 : 404;
            pedido.Response.ContentType = "text/html; charset=utf-8";
            await pedido.Response.OutputStream.WriteAsync(corpo, cancelar);
            pedido.Response.Close();
            if (meu) return q["code"];
        }
    }

    private string? Carregar()
    {
        try
        {
            return File.Exists(_arquivo)
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_arquivo), null, DataProtectionScope.CurrentUser))
                : null;
        }
        catch (Exception ex) { Console.WriteLine($"[GOOGLE] Não consegui ler o acesso guardado: {ex.Message}"); return null; }
    }

    private void Guardar(string renovacao)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_arquivo)!);
        File.WriteAllBytes(_arquivo, ProtectedData.Protect(Encoding.UTF8.GetBytes(renovacao), null, DataProtectionScope.CurrentUser));
    }

    private static string Base64Url(byte[] dados) => Convert.ToBase64String(dados).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
