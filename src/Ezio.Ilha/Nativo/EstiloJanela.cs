using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ezio.Ilha.Nativo;

// A ilha fica por cima de tudo: clicar nela não pode tirar o foco de quem está digitando,
// e ela não deve aparecer no Alt+Tab nem na barra de tarefas. O WPF não expõe esses estilos.
public static class EstiloJanela
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    /// Chamar na SourceInitialized: antes disso a janela ainda não tem HWND.
    public static void Aplicar(Window janela)
    {
        var hwnd = new WindowInteropHelper(janela).Handle;
        var estilo = LerEstendido(hwnd);
        GravarEstendido(hwnd, estilo | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    // As versões "Ptr" só existem no user32 de 64 bits; num processo de 32 bits valem as antigas.
    private static long LerEstendido(IntPtr hwnd) =>
        IntPtr.Size == 8 ? GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() : GetWindowLong(hwnd, GWL_EXSTYLE);

    private static void GravarEstendido(IntPtr hwnd, long estilo)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(estilo));
        else
            SetWindowLong(hwnd, GWL_EXSTYLE, (int)estilo);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
