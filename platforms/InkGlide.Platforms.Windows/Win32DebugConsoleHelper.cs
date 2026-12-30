using System.Runtime.InteropServices;
using System.Text;

namespace InkGlide.Platforms.Windows;

public static class Win32DebugConsoleHelper
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint EnableVirtualTerminalProcessing = 0x0004;
    private const uint CpUtf8 = 65001;
    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;
    private const uint MbTopMost = 0x00040000;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    private static extern nint GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleOutputCP(uint wCodePageID);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleCP(uint wCodePageID);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    public static bool EnsureConsoleAttached(string title)
    {
        try
        {
            var hasConsole = GetConsoleWindow() != nint.Zero;
            if (!hasConsole)
            {
                // 优先附加父终端（如 dotnet run / Windows Terminal）；从桌面双击启动时则分配独立控制台窗口。
                if (!AttachConsole(AttachParentProcess))
                {
                    if (!AllocConsole())
                    {
                        return false;
                    }
                }
            }

            SetConsoleOutputCP(CpUtf8);
            SetConsoleCP(CpUtf8);
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

            EnableAnsiForHandle(StdOutputHandle);
            EnableAnsiForHandle(StdErrorHandle);

            try
            {
                Console.Title = title;
            }
            catch
            {
                // 重定向输出流时设置标题可能抛 IOException，忽略即可。
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void ShowNativeFatalMessageBox(string title, string message)
    {
        try
        {
            MessageBoxW(nint.Zero, message, title, MbOk | MbIconError | MbTopMost);
        }
        catch
        {
            // 忽略极端环境下的原生对话框调用异常。
        }
    }

    private static void EnableAnsiForHandle(int stdHandleId)
    {
        var handle = GetStdHandle(stdHandleId);
        if (handle == nint.Zero || handle == new nint(-1))
        {
            return;
        }

        if (GetConsoleMode(handle, out var mode))
        {
            SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
        }
    }
}
