using System.Runtime.InteropServices;
using System.Text;

namespace Ezio.Ilha.Sistema;

// Vídeo em F11, jogo ou apresentação: a ilha por cima atrapalha. Em tela cheia é a janela em
// primeiro plano que cobre o monitor inteiro (a barra de tarefas inclusive), não só a área útil.
public sealed class DetectorTelaCheia
{
    private const uint MONITOR_DEFAULTTONULL = 0;

    // Área de trabalho e barra de tarefas cobrem o monitor sem ser "tela cheia" de verdade.
    private static readonly HashSet<string> ClassesIgnoradas = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    private readonly uint _processoAtual = (uint)Environment.ProcessId;

    public bool EstaEmTelaCheia()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return false;

        // A própria ilha (e o menu da bandeja) nunca contam.
        GetWindowThreadProcessId(hwnd, out var processo);
        if (processo == _processoAtual)
            return false;

        if (ClassesIgnoradas.Contains(NomeDaClasse(hwnd)))
            return false;

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL);
        if (monitor == IntPtr.Zero || !GetWindowRect(hwnd, out var janela))
            return false;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return false;

        var tela = info.rcMonitor;
        return janela.Left <= tela.Left && janela.Top <= tela.Top && janela.Right >= tela.Right && janela.Bottom >= tela.Bottom;
    }

    private static string NomeDaClasse(IntPtr hwnd)
    {
        var nome = new StringBuilder(256);
        return GetClassName(hwnd, nome, nome.Capacity) > 0 ? nome.ToString() : "";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}
