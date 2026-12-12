namespace EzioHost.Voz;

/// <summary>Frase falada -> comando interno. O reconhecedor só aceita exatamente estas frases.</summary>
public static class FrasesVoz
{
    public static readonly IReadOnlyDictionary<string, string> Comandos = new Dictionary<string, string>
    {
        // --- COMANDOS DE INÍCIO ---
        ["ezio acordar"] = "acordar",
        ["ezio acorda"] = "acordar",
        ["ezio acorde"] = "acordar",
        ["acorda ezio"] = "acordar",
        ["ezio bom dia"] = "acordar",
        ["ezio inicializar"] = "acordar",
        ["ezio sistema online"] = "acordar",
        ["ezio protocolo alfa"] = "acordar",

        // --- COMANDOS PADRÃO ---
        ["ezio bloquear sistema"] = "bloquear",
        ["ezio status"] = "status",
        ["ezio clima"] = "clima",
        ["ezio fazer anotação"] = "anotar",
        ["ezio ler anotações"] = "ler_notas",
        ["ezio limpar anotações"] = "limpar_notas",
        ["ezio ler isso"] = "ler_clipboard",
        ["ezio silêncio"] = "mudo",
        ["ezio aumentar volume"] = "volume_mais",
        ["ezio diminuir volume"] = "volume_menos",
        ["ezio próxima música"] = "proxima",
        ["ezio parar música"] = "play_pause",
        ["ezio tocar música"] = "play_pause",
        ["ezio abrir chrome"] = "abrir_chrome",
        ["ezio abrir spotify"] = "abrir_spotify",
        ["ezio abrir vs code"] = "abrir_code",
        ["ezio abrir calculadora"] = "abrir_calculadora",
        ["ezio quem é você"] = "quem_sou",
    };
}
