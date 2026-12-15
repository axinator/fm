using System.Runtime.InteropServices;

namespace FiFM.Core;

/// <summary>
/// Трей-иконка и всплывающие уведомления Windows через Shell_NotifyIcon
/// (OS-03). Вне Windows все операции являются безопасным no-op.
/// </summary>
public sealed class TrayNotifier : IDisposable
{
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000008;
    private const uint NIfInfo = 0x00000001;

    private readonly IntPtr _hwnd;
    private readonly uint _callbackMessageId;
    private bool _disposed;
    /// <summary>Поддерживается ли трей на текущей платформе.</summary>
    public static bool Supported => OperatingSystem.IsWindows();

    /// <summary>
    /// Создаёт трей-иконку.
    /// </summary>
    /// <param name="hwnd">Дескриптор окна-владельца (для сообщений).</param>
    /// <param name="iconPath">Путь к .ico-файлу (пусто — иконка по умолчанию).</param>
    /// <param name="tooltip">Всплывающая подсказка при наведении.</param>
    public TrayNotifier(IntPtr hwnd, string iconPath = "", string tooltip = "FiFM")
    {
        _hwnd = hwnd;
        if (!Supported || hwnd == IntPtr.Zero) return;
        _callbackMessageId = RegisterWindowMessageW("FiFMTrayNotify");

        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hwnd = hwnd,
            uId = 1,
            uFlags = NifMessage | NifIcon | NifTip | NifInfo,
            uCallbackMessage = _callbackMessageId,
        };

        if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
        {
            data.hIcon = LoadImageW(iconPath, 1, IMAGE_ICON, 0, 0, LR_LOADFROMFILE);
        }
        else
        {
            data.hIcon = LoadIconW(IntPtr.Zero, 32512); // IDI_APPLICATION
        }

        data.szTip = tooltip;
        ShellNotifyIcon(NimAdd, ref data);
    }

    /// <summary>Показывает всплывающее уведомление (балун) в трее.</summary>
    public bool ShowNotification(string title, string text)
    {
        if (_disposed || !Supported || _hwnd == IntPtr.Zero) return false;
        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hwnd = _hwnd,
            uId = 1,
            uFlags = NifInfo,
        };
        data.szInfoTitle = title;
        data.szInfo = text;
        return ShellNotifyIcon(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!Supported || _hwnd == IntPtr.Zero) return;
        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hwnd = _hwnd,
            uId = 1,
        };
        ShellNotifyIcon(NimDelete, ref data);
    }

    private const int IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x10;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint uId;
        public uint uCallbackMessage;
        public uint uFlags;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint msg, ref NotifyIconData iconData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(string name, int image, int type, int cx, int cy, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, int lpIconName);
}
