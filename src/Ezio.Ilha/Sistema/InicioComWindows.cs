using Microsoft.Win32;

namespace Ezio.Ilha.Sistema;

// "Abrir ao iniciar o Windows": um valor na chave Run do usuário, sem precisar de administrador.
// O valor aponta para o executável que está rodando (o da pasta publish/ no dia a dia).
public sealed class InicioComWindows
{
    private const string Chave = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Valor = "EzioIlha";

    private readonly string _caminhoDoExecutavel;

    public InicioComWindows(string caminhoDoExecutavel) => _caminhoDoExecutavel = caminhoDoExecutavel;

    public bool Ativo
    {
        get
        {
            using var chave = Registry.CurrentUser.OpenSubKey(Chave);
            return chave?.GetValue(Valor) is not null;
        }
        set
        {
            using var chave = Registry.CurrentUser.CreateSubKey(Chave);
            if (value)
                chave.SetValue(Valor, $"\"{_caminhoDoExecutavel}\"");
            else
                chave.DeleteValue(Valor, throwOnMissingValue: false);
        }
    }
}
