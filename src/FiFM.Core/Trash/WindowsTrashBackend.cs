namespace FiFM.Core.Trash;

using System.Runtime.InteropServices;

/// <summary>
/// Корзина Windows: SHFileOperation с флагом FOF_ALLOWUNDO
/// (элементы попадают в «Корзину» и могут быть восстановлены).
/// </summary>
public sealed class WindowsTrashBackend : ITrashBackend
{
    private const uint FO_DELETE = 0x3;
    private const ushort FOF_SILENT = 0x4;
    private const ushort FOF_NOCONFIRMATION = 0x10;
    private const ushort FOF_ALLOWUNDO = 0x40;
    private const ushort FOF_NOERRORUI = 0x400;

    public bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    public void SendToTrash(string path)
    {
        if (!IsSupported) throw new NotSupportedException("Корзина доступна только в Windows");
        // pFrom — список путей с двойным завершающим нулём
        var op = new SHFILEOPSTRUCTW
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI,
        };

        var result = SHFileOperation(ref op);
        if (result != 0)
            throw new IOException($"Не удалось поместить «{Path.GetFileName(path)}» в корзину (код {result})");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCTW lpFileOp);
}