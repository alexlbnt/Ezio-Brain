using System.Runtime.InteropServices;

namespace EzioHost.Sistema;

/// <summary>Chamadas diretas ao Windows: bloqueio de tela e teclas de mídia/volume.</summary>
public static class WindowsNativo
{
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

    private const byte VK_VOLUME_MUTE = 0xAD;
    private const byte VK_VOLUME_DOWN = 0xAE;
    private const byte VK_VOLUME_UP = 0xAF;
    private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
    private const byte VK_MEDIA_PREV_TRACK = 0xB1;
    private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public static void BloquearTela() => LockWorkStation();

    public static void ProximaMusica() => Pressionar(VK_MEDIA_NEXT_TRACK);
    public static void MusicaAnterior() => Pressionar(VK_MEDIA_PREV_TRACK);
    public static void TocarPausar() => Pressionar(VK_MEDIA_PLAY_PAUSE);
    public static void Mudo() => Pressionar(VK_VOLUME_MUTE);

    // Volume: só o "key down", repetido; cada um vale um degrau.
    public static void AumentarVolume(int degraus = 5) { for (int i = 0; i < degraus; i++) keybd_event(VK_VOLUME_UP, 0, 0, 0); }
    public static void DiminuirVolume(int degraus = 5) { for (int i = 0; i < degraus; i++) keybd_event(VK_VOLUME_DOWN, 0, 0, 0); }

    private static void Pressionar(byte tecla)
    {
        keybd_event(tecla, 0, 0, 0);
        keybd_event(tecla, 0, KEYEVENTF_KEYUP, 0);
    }
}
