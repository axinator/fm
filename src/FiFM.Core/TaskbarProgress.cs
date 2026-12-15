using System.Runtime.InteropServices;

namespace FiFM.Core;

/// <summary>
/// Освещение панели задач Windows: мигание кнопки и прогресс
/// (OS-03). Реализуется через P/Invoke к user32.dll; вне Windows
/// все операции являются no-op.
/// </summary>
public static class TaskbarProgress
{
    private const int FlashwNoFocus = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uTimeout;
        public UIntPtr uVersion;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool FlashWindowEx(ref FlashInfo pfi);

    /// <summary>Поддерживается ли освещение панели задач на текущей платформе.</summary>
    public static bool Supported => OperatingSystem.IsWindows();

    /// <summary>Мигает кнопкой окна в панели задач (привлечь внимание).</summary>
    /// <param name="hwnd">Дескриптор окна (IntPtr.Zero — без эффекта).</param>
    /// <param name="times">Количество миганий (0 — не мигать).</param>
    /// <param name="timeoutMs">Период мигания, мс.</param>
    public static bool Flash(IntPtr hwnd, int times = 3, int timeoutMs = 250)
    {
        if (!Supported || hwnd == IntPtr.Zero || times <= 0) return false;
        var info = new FlashInfo
        {
            cbSize = (uint)Marshal.SizeOf<FlashInfo>(),
            hwnd = hwnd,
            dwFlags = FlashwNoFocus | (uint)times,
            uTimeout = (uint)timeoutMs,
            uVersion = (UIntPtr)1,
        };
        return FlashWindowEx(ref info);
    }

    /// <summary>
    /// Состояние прогресса кнопки панели задач (для TAPITaskbarList3).
    /// Значения соответствуют COM-перечислению TAPITASKBARPROGRESSSTATE.
    /// </summary>
    public enum ProgressState
    {
        NoProgress = 0,
        Indeterminate = 1,
        Normal = 2,
        Error = 3,
        Paused = 4,
    }

    /// <summary>Свойства задачи окна для панели задач (TAPITASKBARPROGRESSVALUE).</summary>
    public enum ProgressValue
    {
        None = 0,
        Indeterminate = 1,
        Normal = 2,
        Error = 3,
        Paused = 4,
    }

    // ===== Прогресс в панели задач (ITaskbarList3, COM) =====

    private const uint TBPIMNormal = 0;

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);
        [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        [PreserveSig] int SetProgressState(IntPtr hwnd, ProgressState state);
    }

    private static ITaskbarList3? _taskbar;

    // Активация COM через CLSID использует reflection внутри рантайма.
    // ITaskbarList3 объявлен ComImport: его методы — слоты vtable, а активация
    // выполняется встроенной COM-поддержкой рантайма, поэтому предупреждения
    // IL2072/IL2026 для этого вызова — ложные срабатывания триммера.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static ITaskbarList3 GetTaskbar()
    {
        if (_taskbar is not null) return _taskbar;
        var type = Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"));
        if (type is null) throw new InvalidOperationException("ITaskbarList3 недоступен");
#pragma warning disable IL2072, IL2026 // COM-активация через CLSID: ложное срабатывание триммера (ComImport-интерфейс)
        _taskbar = (ITaskbarList3)Activator.CreateInstance(type)!;
#pragma warning restore IL2072, IL2026
        _taskbar.HrInit();
        return _taskbar;
    }

    /// <summary>Устанавливает прогресс операции на кнопке окна в панели задач.</summary>
    /// <param name="hwnd">Дескриптор окна.</param>
    /// <param name="state">Состояние (нет прогресса/неопределённый/нормальный/ошибка).</param>
    /// <param name="completed">Выполнено единиц.</param>
    /// <param name="total">Всего единиц (0 — неопределённый прогресс).</param>
    public static bool SetProgress(IntPtr hwnd, ProgressState state, ulong completed = 0, ulong total = 0)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero) return false;
        try
        {
            var tb = GetTaskbar();
            if (total == 0) state = state == ProgressState.Normal ? ProgressState.Indeterminate : state;
            tb.SetProgressState(hwnd, state);
            if (state == ProgressState.Normal && total > 0)
                tb.SetProgressValue(hwnd, completed, total);
            return true;
        }
        catch
        {
            return false; // COM-ошибки не должны ронять приложение
        }
    }

    /// <summary>Сбрасывает прогресс кнопки окна.</summary>
    public static bool ClearProgress(IntPtr hwnd) =>
        SetProgress(hwnd, ProgressState.NoProgress);
}
