// Agy Computer Use - Native Windows CUA Helper
// Architecture, disruption levels, UIA traversal format, and Win32 safety invariants
// adapted from DeepSeek Harness (deepseek-ai/deepseek-harness dsh-v0.3.0-rc.4, MIT License).
// Targets .NET Framework 4.x (C# 5.0) for zero-SDK compilation via system csc.exe.

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Forms = System.Windows.Forms;

namespace Agy.ComputerUse.Windows
{
    internal sealed class NativeFailure : Exception
    {
        public string Code { get; private set; }
        public NativeFailure(string code, string message) : base(message)
        {
            Code = code;
        }
    }

    internal static class Win32
    {
        public const int SM_CXDOUBLECLK = 36;
        public const int SM_CYDOUBLECLK = 37;
        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;

        public const int GWL_EXSTYLE = -20;
        public const int GCL_STYLE = -26;
        public const uint WS_EX_TRANSPARENT = 0x00000020;
        public const uint WS_EX_TOOLWINDOW = 0x00000080;
        public const uint WS_EX_LAYERED = 0x00080000;
        public const uint CS_DBLCLKS = 0x0008;
        public const uint GW_HWNDPREV = 3;
        public const int RGN_AND = 1;
        public const int RGN_DIFF = 4;
        public const int NULLREGION = 1;

        public const uint CWP_SKIPINVISIBLE = 0x0001;
        public const uint CWP_SKIPDISABLED = 0x0002;
        public const uint CWP_SKIPTRANSPARENT = 0x0004;

        public const uint WM_SETFOCUS = 0x0007;
        public const uint WM_SETTEXT = 0x000C;
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        public const uint WM_KEYDOWN = 0x0100;
        public const uint WM_KEYUP = 0x0101;
        public const uint WM_CHAR = 0x0102;
        public const uint WM_INPUT = 0x00FF;
        public const uint WM_MOUSEMOVE = 0x0200;
        public const uint WM_LBUTTONDOWN = 0x0201;
        public const uint WM_LBUTTONUP = 0x0202;
        public const uint WM_LBUTTONDBLCLK = 0x0203;
        public const uint WM_RBUTTONDOWN = 0x0204;
        public const uint WM_RBUTTONUP = 0x0205;
        public const uint WM_RBUTTONDBLCLK = 0x0206;
        public const uint WM_MBUTTONDOWN = 0x0207;
        public const uint WM_MBUTTONUP = 0x0208;
        public const uint WM_MBUTTONDBLCLK = 0x0209;
        public const uint WM_MOUSEWHEEL = 0x020A;
        public const uint WM_MOUSEHWHEEL = 0x020E;

        public const uint RIDEV_REMOVE = 0x00000001;
        public const uint RIDEV_INPUTSINK = 0x00000100;
        public const uint RID_INPUT = 0x10000003;

        public const uint MK_LBUTTON = 0x0001;
        public const uint MK_RBUTTON = 0x0002;
        public const uint MK_SHIFT = 0x0004;
        public const uint MK_CONTROL = 0x0008;
        public const uint MK_MBUTTON = 0x0010;

        public const uint INPUT_MOUSE = 0;
        public const uint INPUT_KEYBOARD = 1;

        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;

        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint MOUSEEVENTF_HWHEEL = 0x1000;
        public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_MINIMIZE = 6;
        public const int SW_RESTORE = 9;

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_NOSENDCHANGING = 0x0200;
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        public const uint PW_RENDERFULLCONTENT = 0x00000002;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        public const int DWMWA_CLOAKED = 14;

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint TOKEN_QUERY = 0x0008;
        public const int TokenIntegrityLevel = 25;

        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left; public int Top; public int Right; public int Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct GUITHREADINFO
        {
            public uint cbSize;
            public uint flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort UsagePage;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER
        {
            public uint Type;
            public uint Size;
            public IntPtr Device;
            public IntPtr Parameter;
        }

        // RAWMOUSE and RAWKEYBOARD store fields at different offsets.
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        public struct RAWINPUTPAYLOAD
        {
            [FieldOffset(2)] public ushort KeyboardFlags;
            [FieldOffset(4)] public ushort MouseButtons;
            [FieldOffset(6)] public ushort KeyboardVKey;
            [FieldOffset(20)] public uint MouseExtra;
            [FieldOffset(12)] public uint KeyboardExtra;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTPACKET
        {
            public RAWINPUTHEADER Header;
            public RAWINPUTPAYLOAD Data;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
        public static extern UIntPtr GetClassLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetKeyboardState([Out] byte[] lpKeyState);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetKeyboardState([In] byte[] lpKeyState);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
        public static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

        [DllImport("user32.dll")]
        public static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern short VkKeyScanEx(char ch, IntPtr dwhkl);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [DllImport("gdi32.dll")]
        public static extern int CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int fnCombineMode);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        public static extern IntPtr ChildWindowFromPointEx(IntPtr hwndParent, POINT pt, uint uFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, out RAWINPUTPACKET pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll")]
        public static extern uint GetMessageTime();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out uint pvParam, uint fWinIni);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr OpenInputDesktop(uint dwFlags, [MarshalAs(UnmanagedType.Bool)] bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetUserObjectInformation(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WTSQuerySessionInformation(IntPtr hServer, int sessionId, int wtsInfoClass, out IntPtr ppBuffer, out int pBytesReturned);

        [DllImport("wtsapi32.dll")]
        public static extern void WTSFreeMemory(IntPtr pMemory);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, IntPtr TokenInformation, uint TokenInformationLength, out uint ReturnLength);

        [DllImport("advapi32.dll")]
        public static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

        [DllImport("advapi32.dll")]
        public static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);
    }

    internal static class DesktopSession
    {
        public static readonly uint CurrentSessionId;
        public static readonly uint? HelperIntegrityLevel;

        static DesktopSession()
        {
            using (var proc = Process.GetCurrentProcess())
            {
                CurrentSessionId = (uint)proc.SessionId;
            }
            HelperIntegrityLevel = ReadIntegrityLevel(Win32.GetCurrentProcess());
        }

        public static bool? IsLocked()
        {
            IntPtr buffer;
            int bytes;
            using (var proc = Process.GetCurrentProcess())
            {
                if (!Win32.WTSQuerySessionInformation(IntPtr.Zero, proc.SessionId, 8, out buffer, out bytes))
                    return null;
                try
                {
                    if (bytes < sizeof(int) || Marshal.ReadInt32(buffer) != 0)
                        return true;
                }
                finally
                {
                    Win32.WTSFreeMemory(buffer);
                }
            }
            IntPtr desktop = Win32.OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero)
                return Marshal.GetLastWin32Error() == 5 ? (bool?)true : null;
            try
            {
                var name = new StringBuilder(256);
                int needed;
                if (!Win32.GetUserObjectInformation(desktop, 2, name, name.Capacity * sizeof(char), out needed))
                    return null;
                return !string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                Win32.CloseDesktop(desktop);
            }
        }

        public static void RequireInteractive()
        {
            if (IsLocked() == true)
                throw new NativeFailure("SESSION_LOCKED", "Windows session is locked; unlock the desktop before observing or sending input.");
        }

        public static bool IsElevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public static uint? ReadProcessIntegrity(uint pid)
        {
            IntPtr hProc = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try { return ReadIntegrityLevel(hProc); }
            finally { Win32.CloseHandle(hProc); }
        }

        public static uint? ReadIntegrityLevel(IntPtr hProcess)
        {
            IntPtr token;
            if (!Win32.OpenProcessToken(hProcess, Win32.TOKEN_QUERY, out token)) return null;
            try
            {
                uint needed;
                Win32.GetTokenInformation(token, Win32.TokenIntegrityLevel, IntPtr.Zero, 0, out needed);
                if (needed == 0) return null;
                IntPtr buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!Win32.GetTokenInformation(token, Win32.TokenIntegrityLevel, buffer, needed, out needed))
                        return null;
                    Win32.TOKEN_MANDATORY_LABEL label = (Win32.TOKEN_MANDATORY_LABEL)Marshal.PtrToStructure(buffer, typeof(Win32.TOKEN_MANDATORY_LABEL));
                    IntPtr countPtr = Win32.GetSidSubAuthorityCount(label.Label.Sid);
                    if (countPtr == IntPtr.Zero) return null;
                    byte count = Marshal.ReadByte(countPtr);
                    if (count == 0) return null;
                    IntPtr ridPtr = Win32.GetSidSubAuthority(label.Label.Sid, (uint)(count - 1));
                    if (ridPtr == IntPtr.Zero) return null;
                    return (uint)Marshal.ReadInt32(ridPtr);
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { Win32.CloseHandle(token); }
        }

        public static void RequireControllable(uint pid)
        {
            uint? targetLevel = ReadProcessIntegrity(pid);
            if (!targetLevel.HasValue || !HelperIntegrityLevel.HasValue)
                throw new NativeFailure("PERMISSION_DENIED", "Cannot verify target window process integrity (likely an elevated/system process); only screenshots may work.");
            if (targetLevel.Value > HelperIntegrityLevel.Value)
                throw new NativeFailure("PERMISSION_DENIED", "Target window runs at a higher privilege level (Administrator/UAC) than this helper; Windows UIPI blocks input.");
        }

        public static long GetSystemLastInputIdleMs()
        {
            var info = new Win32.LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Win32.LASTINPUTINFO));
            if (!Win32.GetLastInputInfo(ref info)) return long.MaxValue;
            uint now = (uint)Environment.TickCount;
            uint elapsed = unchecked(now - info.dwTime);
            return (long)elapsed;
        }

        public static long GetIdleMs()
        {
            return DesktopActivityMonitor.Instance.GetIdleMs(false);
        }

        public static long GetKeyboardIdleMs()
        {
            return DesktopActivityMonitor.Instance.GetIdleMs(true);
        }

        public static Dictionary<string, object> GetIdleStatus()
        {
            return DesktopActivityMonitor.Instance.GetStatus();
        }

        public static bool WaitForInputGap(int quietForMs, int maxWaitMs, bool keyboardOnly, out long idleMs)
        {
            idleMs = keyboardOnly ? GetKeyboardIdleMs() : GetIdleMs();
            if (quietForMs <= 0) return true;
            if (idleMs >= quietForMs) return true;
            if (maxWaitMs <= 0) return false;

            var sw = Stopwatch.StartNew();
            while (true)
            {
                idleMs = keyboardOnly ? GetKeyboardIdleMs() : GetIdleMs();
                if (idleMs >= quietForMs) return true;
                long remaining = maxWaitMs - sw.ElapsedMilliseconds;
                if (remaining <= 0) return false;
                long needed = Math.Max(25L, quietForMs - idleMs);
                int sleepMs = (int)Math.Min(Math.Min(needed, 100L), remaining);
                Thread.Sleep(Math.Max(15, sleepMs));
            }
        }

        public static Dictionary<string, object> MakeUserActiveResult(bool keyboardOnly, long idleMs, int maxWaitMs)
        {
            return new Dictionary<string, object>
            {
                { "dispatched", false },
                { "userActive", true },
                { "code", "USER_ACTIVE" },
                { "idleMs", idleMs },
                { "inputScope", keyboardOnly ? "keyboard" : "all" },
                { "message", string.Format(
                    "Recent {0} activity ({1}ms ago); waiting budget ({2}ms) elapsed without interrupting user.",
                    keyboardOnly ? "keyboard" : "user input", idleMs, maxWaitMs) }
            };
        }
    }

    // Raw Input monitor separating keyboard vs mouse input and filtering out our own SendInput AgentTag.
    // Adapted from DeepSeek Harness DesktopActivity.cs (dsh-v0.3.0-rc.4, MIT License).
    internal sealed class DesktopActivityMonitor : IDisposable
    {
        public const uint AgentInputTagU32 = 0x41475943; // "AGYC"
        public static readonly DesktopActivityMonitor Instance = new DesktopActivityMonitor();

        private static readonly bool TestModeEnabled =
            string.Equals(Environment.GetEnvironmentVariable("AGY_CUA_TEST_MODE"), "1", StringComparison.Ordinal);
        private static readonly string TestIdleFile =
            TestModeEnabled ? (Environment.GetEnvironmentVariable("AGY_CUA_TEST_IDLE_FILE") ?? "") : "";
        private static readonly JavaScriptSerializer TestJson = new JavaScriptSerializer();

        private bool TryReadTestFileOverride(out long allIdle, out long keyIdle, out long mouseIdle, out string cursorWin)
        {
            allIdle = 0;
            keyIdle = 0;
            mouseIdle = 0;
            cursorWin = null;
            if (!TestModeEnabled || string.IsNullOrEmpty(TestIdleFile)) return false;
            try
            {
                if (!File.Exists(TestIdleFile)) return false;
                string raw = File.ReadAllText(TestIdleFile, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return false;
                var map = TestJson.DeserializeObject(raw) as IDictionary<string, object>;
                if (map == null) return false;
                object v;
                allIdle = (map.TryGetValue("allIdleMs", out v) && v != null) ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 10000L;
                keyIdle = (map.TryGetValue("keyboardIdleMs", out v) && v != null) ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : allIdle;
                mouseIdle = (map.TryGetValue("mouseIdleMs", out v) && v != null) ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : allIdle;
                if (map.TryGetValue("cursorWindowId", out v) && v != null) cursorWin = Convert.ToString(v, CultureInfo.InvariantCulture);
                if (map.TryGetValue("triggerEmergencyStop", out v) && v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture))
                {
                    if (!_emergencyStopped) TriggerEmergencyStop("double_esc");
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private Forms.ApplicationContext _appContext;
        private RawInputSinkWindow _sink;
        private long _lastAllInput;
        private long _lastKeyboardInput;
        private long _lastMouseInput;
        private volatile bool _rawInputActive;
        private volatile bool _disposed;

        // Global physical emergency stop: passive Double-Esc detection (two taps within 450ms).
        private const ushort VK_ESCAPE = 0x1B;
        private const long DoubleEscWindowMs = 450L;
        private long _lastEscDownTick;
        private bool _escReleased = true;
        private volatile bool _emergencyStopped;
        private int _emergencyStopCount;
        private string _emergencyStopTrigger;
        public Action<string, int> OnEmergencyStop;

        // Test-only deterministic idle override (gated by AGY_CUA_TEST_MODE=1).
        private readonly object _testLock = new object();
        private bool _hasTestOverride;
        private long _testAllIdleMs;
        private long _testKeyboardIdleMs;
        private long _testMouseIdleMs;
        private string _testCursorWindowId;

        private DesktopActivityMonitor()
        {
            long initial = ReadInitialLastInputTick();
            _lastAllInput = initial;
            _lastKeyboardInput = initial;
            _lastMouseInput = initial;

            _thread = new Thread(RunMessageLoop);
            _thread.Name = "AgyCuaRawInput";
            _thread.IsBackground = true;
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.Wait(2000);
        }

        private static long ExpandTick(uint tick32)
        {
            long now = (long)Win32.GetTickCount64();
            return now - (long)unchecked((uint)now - tick32);
        }

        private static long ReadInitialLastInputTick()
        {
            var info = new Win32.LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Win32.LASTINPUTINFO));
            if (Win32.GetLastInputInfo(ref info))
                return ExpandTick(info.dwTime);
            return (long)Win32.GetTickCount64();
        }

        private void RunMessageLoop()
        {
            try
            {
                _sink = new RawInputSinkWindow(this);
                _rawInputActive = _sink.Registered;
                _appContext = new Forms.ApplicationContext();
                _ready.Set();
                Forms.Application.Run(_appContext);
            }
            catch
            {
                _rawInputActive = false;
                _ready.Set();
            }
            finally
            {
                if (_sink != null)
                {
                    try { _sink.Dispose(); }
                    catch { }
                }
            }
        }

        private void RecordInput(bool isKeyboard, long eventTick)
        {
            UpdateMax(ref _lastAllInput, eventTick);
            if (isKeyboard) UpdateMax(ref _lastKeyboardInput, eventTick);
            else UpdateMax(ref _lastMouseInput, eventTick);
        }

        private void HandleKeyboardKey(ushort vkey, ushort flags, long tick)
        {
            if (vkey != VK_ESCAPE)
            {
                _lastEscDownTick = 0;
                return;
            }
            bool isUp = (flags & 1) != 0;
            if (isUp)
            {
                _escReleased = true;
                return;
            }
            if (!_escReleased) return; // Ignore auto-repeat while key stays held.
            _escReleased = false;

            long prev = _lastEscDownTick;
            if (prev > 0 && (tick - prev) >= 15 && (tick - prev) <= DoubleEscWindowMs)
            {
                _lastEscDownTick = 0;
                TriggerEmergencyStop("double_esc");
            }
            else
            {
                _lastEscDownTick = tick;
            }
        }

        public Dictionary<string, object> TriggerEmergencyStop(string trigger)
        {
            _emergencyStopped = true;
            _emergencyStopTrigger = string.IsNullOrEmpty(trigger) ? "double_esc" : trigger;
            int count = Interlocked.Increment(ref _emergencyStopCount);
            Action<string, int> handler = OnEmergencyStop;
            if (handler != null)
            {
                try { handler(_emergencyStopTrigger, count); }
                catch { }
            }
            return new Dictionary<string, object>
            {
                { "emergencyStopped", true },
                { "trigger", _emergencyStopTrigger },
                { "count", count }
            };
        }

        public Dictionary<string, object> ClearEmergencyStop()
        {
            _emergencyStopped = false;
            _emergencyStopTrigger = null;
            _lastEscDownTick = 0;
            _escReleased = true;
            return new Dictionary<string, object>
            {
                { "emergencyStopped", false },
                { "count", _emergencyStopCount }
            };
        }

        public bool IsEmergencyStopped { get { return _emergencyStopped; } }

        private static void UpdateMax(ref long location, long value)
        {
            while (true)
            {
                long current = Interlocked.Read(ref location);
                if (value <= current) return;
                if (Interlocked.CompareExchange(ref location, value, current) == current) return;
            }
        }

        public long GetIdleMs(bool keyboardOnly)
        {
            if (TestModeEnabled)
            {
                long fAll, fKey, fMouse;
                string fWin;
                if (TryReadTestFileOverride(out fAll, out fKey, out fMouse, out fWin))
                    return keyboardOnly ? fKey : fAll;
                lock (_testLock)
                {
                    if (_hasTestOverride)
                        return keyboardOnly ? _testKeyboardIdleMs : _testAllIdleMs;
                }
            }
            if (!_rawInputActive)
                return DesktopSession.GetSystemLastInputIdleMs();
            long now = (long)Win32.GetTickCount64();
            long stamp = keyboardOnly ? Interlocked.Read(ref _lastKeyboardInput) : Interlocked.Read(ref _lastAllInput);
            long diff = now - stamp;
            return diff < 0 ? 0 : diff;
        }

        public long GetMouseIdleMs()
        {
            if (TestModeEnabled)
            {
                long fAll, fKey, fMouse;
                string fWin;
                if (TryReadTestFileOverride(out fAll, out fKey, out fMouse, out fWin))
                    return fMouse;
                lock (_testLock)
                {
                    if (_hasTestOverride) return _testMouseIdleMs;
                }
            }
            if (!_rawInputActive)
                return DesktopSession.GetSystemLastInputIdleMs();
            long now = (long)Win32.GetTickCount64();
            long diff = now - Interlocked.Read(ref _lastMouseInput);
            return diff < 0 ? 0 : diff;
        }

        public Dictionary<string, object> GetStatus()
        {
            string cursorWinId = null;
            if (TestModeEnabled)
            {
                long fAll, fKey, fMouse;
                string fWin;
                if (TryReadTestFileOverride(out fAll, out fKey, out fMouse, out fWin) && !string.IsNullOrEmpty(fWin))
                {
                    cursorWinId = fWin;
                }
                else
                {
                    lock (_testLock)
                    {
                        if (_hasTestOverride && !string.IsNullOrEmpty(_testCursorWindowId))
                            cursorWinId = _testCursorWindowId;
                    }
                }
            }
            if (cursorWinId == null)
            {
                Win32.POINT cur;
                if (Win32.GetCursorPos(out cur))
                {
                    IntPtr top = Win32.GetAncestor(Win32.WindowFromPoint(cur), 2);
                    if (top != IntPtr.Zero) cursorWinId = top.ToInt64().ToString(CultureInfo.InvariantCulture);
                }
            }

            return new Dictionary<string, object>
            {
                { "allIdleMs", GetIdleMs(false) },
                { "keyboardIdleMs", GetIdleMs(true) },
                { "mouseIdleMs", GetMouseIdleMs() },
                { "rawInputActive", _rawInputActive },
                { "cursorWindowId", cursorWinId },
                { "emergencyStopped", _emergencyStopped },
                { "emergencyStopCount", _emergencyStopCount },
                { "emergencyStopTrigger", _emergencyStopTrigger }
            };
        }

        public Dictionary<string, object> SetTestOverride(bool clear, long allIdleMs, long keyboardIdleMs, long mouseIdleMs, string cursorWindowId)
        {
            if (!TestModeEnabled)
                throw new NativeFailure("UNSUPPORTED", "setTestIdleOverride is only available when AGY_CUA_TEST_MODE=1.");
            lock (_testLock)
            {
                if (clear)
                {
                    _hasTestOverride = false;
                    _testCursorWindowId = null;
                }
                else
                {
                    _hasTestOverride = true;
                    _testAllIdleMs = Math.Max(0, allIdleMs);
                    _testKeyboardIdleMs = Math.Max(0, keyboardIdleMs);
                    _testMouseIdleMs = Math.Max(0, mouseIdleMs);
                    _testCursorWindowId = cursorWindowId;
                }
            }
            return GetStatus();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_appContext != null) _appContext.ExitThread();
            }
            catch { }
        }

        private sealed class RawInputSinkWindow : Forms.NativeWindow, IDisposable
        {
            private readonly DesktopActivityMonitor _owner;
            private readonly uint _headerSize = (uint)Marshal.SizeOf(typeof(Win32.RAWINPUTHEADER));
            public bool Registered { get; private set; }

            public RawInputSinkWindow(DesktopActivityMonitor owner)
            {
                _owner = owner;
                var cp = new Forms.CreateParams();
                cp.Parent = new IntPtr(-3); // HWND_MESSAGE
                CreateHandle(cp);
                Registered = Register(Win32.RIDEV_INPUTSINK, Handle);
            }

            private static bool Register(uint flags, IntPtr target)
            {
                var devices = new Win32.RAWINPUTDEVICE[]
                {
                    new Win32.RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = flags, Target = target }, // Mouse
                    new Win32.RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = flags, Target = target }  // Keyboard
                };
                return Win32.RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(Win32.RAWINPUTDEVICE)));
            }

            protected override void WndProc(ref Forms.Message m)
            {
                if (m.Msg == (int)Win32.WM_INPUT)
                {
                    Win32.RAWINPUTPACKET packet;
                    uint size = (uint)Marshal.SizeOf(typeof(Win32.RAWINPUTPACKET));
                    uint got = Win32.GetRawInputData(m.LParam, Win32.RID_INPUT, out packet, ref size, _headerSize);
                    if (got != uint.MaxValue)
                    {
                        bool isUserInput = false;
                        bool isKeyboard = false;
                        if (packet.Header.Type == 0) // RIM_TYPEMOUSE
                        {
                            isUserInput = (packet.Header.Device != IntPtr.Zero) || (packet.Data.MouseExtra != AgentInputTagU32);
                        }
                        else if (packet.Header.Type == 1) // RIM_TYPEKEYBOARD
                        {
                            isUserInput = (packet.Header.Device != IntPtr.Zero) || (packet.Data.KeyboardExtra != AgentInputTagU32);
                            isKeyboard = true;
                        }
                        if (isUserInput)
                        {
                            long t = ExpandTick(Win32.GetMessageTime());
                            _owner.RecordInput(isKeyboard, t);
                            if (isKeyboard)
                            {
                                _owner.HandleKeyboardKey(packet.Data.KeyboardVKey, packet.Data.KeyboardFlags, t);
                            }
                        }
                    }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                try
                {
                    if (Registered) Register(Win32.RIDEV_REMOVE, IntPtr.Zero);
                }
                catch { }
                finally
                {
                    if (Handle != IntPtr.Zero) DestroyHandle();
                }
            }
        }
    }

    internal sealed class WindowInfo
    {
        public IntPtr Handle;
        public string WindowId;
        public uint Pid;
        public string ProcessName;
        public string ExecutablePath;
        public string AppId;
        public string Title;
        public Win32.RECT Bounds;
        public uint Dpi;
        public bool IsOnScreen;
        public bool IsMinimized;
        public bool IsForeground;
        public bool IsOccluded;
        public bool IsElevated;

        public Dictionary<string, object> ToMap()
        {
            var m = new Dictionary<string, object>();
            m["windowId"] = WindowId;
            m["pid"] = (int)Pid;
            m["processName"] = ProcessName;
            m["executablePath"] = ExecutablePath;
            m["appId"] = AppId;
            m["title"] = Title;
            m["bounds"] = new Dictionary<string, object>
            {
                { "x", Bounds.Left },
                { "y", Bounds.Top },
                { "width", Bounds.Width },
                { "height", Bounds.Height }
            };
            m["dpi"] = (int)Dpi;
            m["isOnScreen"] = IsOnScreen;
            m["isMinimized"] = IsMinimized;
            m["isForeground"] = IsForeground;
            m["isOccluded"] = IsOccluded;
            m["isElevated"] = IsElevated;
            return m;
        }
    }

    internal sealed class ElementRef
    {
        public AutomationElement Element;
        public IntPtr WindowHandle;
        public bool HasCenter;
        public double CenterX;
        public double CenterY;
        public double BoundsX;
        public double BoundsY;
        public double BoundsW;
        public double BoundsH;
        public bool IsInteractive;
        public string Name;
        public string ControlType;
    }

    internal sealed class SnapshotState
    {
        public string SnapshotId;
        public IntPtr WindowHandle;
        public Win32.RECT Bounds;
        public uint Dpi;
        public bool Details;
        public string Filter;
        public int MatchedCount;
        public List<string> Lines;
        public List<string> CanonicalLines;
        public Dictionary<string, ElementRef> Elements;
        public int VisitedCount;
        public int TotalElements;
        public bool TotalElementsExact;
        public int Offset;
        public int? NextOffset;
        public string ResumeFromElementId;
    }

    internal sealed class HeldInputEntry
    {
        public string Kind; // "key" or "mouse"
        public string Name;
        public bool SystemInput;
        public IntPtr WindowHandle;
        public Action Release;
    }

    internal sealed class StaWorker : IDisposable
    {
        private readonly Queue<Action> _queue = new Queue<Action>();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _thread;
        private volatile bool _disposed;

        public StaWorker(string name)
        {
            _thread = new Thread(Run);
            _thread.Name = name;
            _thread.IsBackground = true;
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public void Dispose()
        {
            _disposed = true;
            _signal.Set();
        }

        private void Run()
        {
            Win32.SetProcessDpiAwarenessContext(new IntPtr(-4));
            while (!_disposed)
            {
                Action work = null;
                lock (_queue)
                {
                    if (_queue.Count > 0) work = _queue.Dequeue();
                }
                if (work != null)
                {
                    work();
                }
                else
                {
                    _signal.WaitOne(50);
                }
            }
        }

        public T Invoke<T>(Func<T> fn)
        {
            T result = default(T);
            Exception error = null;
            using (var done = new ManualResetEventSlim(false))
            {
                lock (_queue)
                {
                    _queue.Enqueue(delegate
                    {
                        try { result = fn(); }
                        catch (Exception ex) { error = ex; }
                        finally { done.Set(); }
                    });
                }
                _signal.Set();
                done.Wait();
            }
            if (error != null) throw error;
            return result;
        }
    }

    internal static class WindowDiscovery
    {
        public static bool TryGetVisibleBounds(IntPtr hwnd, out Win32.RECT rect)
        {
            if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf(typeof(Win32.RECT))) == 0
                && rect.Width > 0 && rect.Height > 0)
                return true;
            if (Win32.GetWindowRect(hwnd, out rect) && rect.Width > 0 && rect.Height > 0)
                return true;
            rect = new Win32.RECT();
            return false;
        }

        public static bool IsOnScreen(IntPtr hwnd)
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd)) return false;
            int cloaked;
            if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                return false;
            return true;
        }

        // Mirrors Chromium's NativeWindowOcclusionTrackerWin: subtracts higher-Z opaque non-layered windows from hwnd's visible region.
        public static bool IsWindowCompletelyOccluded(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd) || !IsOnScreen(hwnd)) return true;
            Win32.RECT targetRect;
            if (!TryGetVisibleBounds(hwnd, out targetRect)) return true;

            IntPtr uncovered = Win32.CreateRectRgn(targetRect.Left, targetRect.Top, targetRect.Right, targetRect.Bottom);
            if (uncovered == IntPtr.Zero) return false;
            try
            {
                int vsX = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN);
                int vsY = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
                int vsW = Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN);
                int vsH = Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN);
                if (vsW > 0 && vsH > 0)
                {
                    IntPtr screenRgn = Win32.CreateRectRgn(vsX, vsY, vsX + vsW, vsY + vsH);
                    if (screenRgn != IntPtr.Zero)
                    {
                        int clamped = Win32.CombineRgn(uncovered, uncovered, screenRgn, Win32.RGN_AND);
                        Win32.DeleteObject(screenRgn);
                        if (clamped == Win32.NULLREGION) return true;
                    }
                }

                IntPtr cur = Win32.GetWindow(hwnd, Win32.GW_HWNDPREV);
                int guard = 0;
                while (cur != IntPtr.Zero && guard++ < 500)
                {
                    if (Win32.IsWindowVisible(cur) && !Win32.IsIconic(cur))
                    {
                        int cloaked;
                        bool isCloaked = (Win32.DwmGetWindowAttribute(cur, Win32.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0);
                        if (!isCloaked)
                        {
                            long ex = Win32.GetWindowLongPtr(cur, Win32.GWL_EXSTYLE).ToInt64();
                            if ((ex & (Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED)) == 0)
                            {
                                Win32.RECT above;
                                if (TryGetVisibleBounds(cur, out above)
                                    && above.Right > targetRect.Left && above.Left < targetRect.Right
                                    && above.Bottom > targetRect.Top && above.Top < targetRect.Bottom)
                                {
                                    IntPtr aboveRgn = Win32.CreateRectRgn(above.Left, above.Top, above.Right, above.Bottom);
                                    if (aboveRgn != IntPtr.Zero)
                                    {
                                        int rem = Win32.CombineRgn(uncovered, uncovered, aboveRgn, Win32.RGN_DIFF);
                                        Win32.DeleteObject(aboveRgn);
                                        if (rem == Win32.NULLREGION) return true;
                                    }
                                }
                            }
                        }
                    }
                    cur = Win32.GetWindow(cur, Win32.GW_HWNDPREV);
                }
                return false;
            }
            finally
            {
                Win32.DeleteObject(uncovered);
            }
        }

        public static bool IsEligibleTopLevel(IntPtr hwnd)
        {
            if (Win32.GetAncestor(hwnd, 2) != hwnd) return false;
            long ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
            if ((ex & Win32.WS_EX_TOOLWINDOW) != 0) return false;
            if (!Win32.IsWindowVisible(hwnd)) return false;
            Win32.RECT rect;
            if (!Win32.GetWindowRect(hwnd, out rect)) return false;
            if (!Win32.IsIconic(hwnd) && (rect.Width <= 0 || rect.Height <= 0)) return false;
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid > int.MaxValue) return false;
            uint sessionId;
            if (!Win32.ProcessIdToSessionId(pid, out sessionId) || sessionId != DesktopSession.CurrentSessionId) return false;
            var cls = new StringBuilder(256);
            int len = Win32.GetClassName(hwnd, cls, cls.Capacity);
            if (len <= 0) return false;
            string className = cls.ToString(0, len);
            if (string.Equals(className, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        public static string ReadTitle(IntPtr hwnd)
        {
            int len = Win32.GetWindowTextLength(hwnd);
            if (len <= 0) return "";
            if (len > 4096) len = 4096;
            var sb = new StringBuilder(len + 1);
            Win32.GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string ReadExecutablePath(IntPtr hProc)
        {
            uint size = 1024;
            var sb = new StringBuilder((int)size);
            if (Win32.QueryFullProcessImageName(hProc, 0, sb, ref size))
                return sb.ToString(0, (int)Math.Min(size, (uint)sb.Length));
            return null;
        }

        public static string ReadProcessAumid(IntPtr hProc)
        {
            uint len = 0;
            int st = Win32.GetApplicationUserModelId(hProc, ref len, null);
            if (st != 122 || len == 0 || len > 4096) return null;
            var sb = new StringBuilder((int)len);
            st = Win32.GetApplicationUserModelId(hProc, ref len, sb);
            return st == 0 ? sb.ToString() : null;
        }

        public static WindowInfo DescribeWindow(IntPtr hwnd, IntPtr fgRoot)
        {
            if (!Win32.IsWindow(hwnd)) return null;
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid > int.MaxValue) return null;

            string procName = "";
            try
            {
                using (var p = Process.GetProcessById((int)pid)) { procName = p.ProcessName; }
            }
            catch { return null; }

            string exePath = null;
            string aumid = null;
            bool elevated = false;
            IntPtr hProc = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    aumid = ReadProcessAumid(hProc);
                    exePath = ReadExecutablePath(hProc);
                    uint? lvl = DesktopSession.ReadIntegrityLevel(hProc);
                    if (lvl.HasValue && DesktopSession.HelperIntegrityLevel.HasValue && lvl.Value > DesktopSession.HelperIntegrityLevel.Value)
                        elevated = true;
                }
                finally { Win32.CloseHandle(hProc); }
            }
            else
            {
                if (Marshal.GetLastWin32Error() == 5) elevated = true;
            }

            string appId = !string.IsNullOrEmpty(aumid) ? aumid : (!string.IsNullOrEmpty(exePath) ? exePath : procName);
            Win32.RECT bounds;
            TryGetVisibleBounds(hwnd, out bounds);
            uint dpi = Win32.GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;

            bool isMinimized = Win32.IsIconic(hwnd);
            bool isForeground = (hwnd == fgRoot);
            bool isOccluded = !isForeground && (isMinimized || IsWindowCompletelyOccluded(hwnd));

            return new WindowInfo
            {
                Handle = hwnd,
                WindowId = hwnd.ToInt64().ToString(CultureInfo.InvariantCulture),
                Pid = pid,
                ProcessName = procName,
                ExecutablePath = exePath ?? "",
                AppId = appId,
                Title = ReadTitle(hwnd),
                Bounds = bounds,
                Dpi = dpi,
                IsOnScreen = IsOnScreen(hwnd),
                IsMinimized = isMinimized,
                IsForeground = isForeground,
                IsOccluded = isOccluded,
                IsElevated = elevated
            };
        }

        public static List<WindowInfo> EnumerateWindows()
        {
            var handles = new List<IntPtr>();
            Win32.EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (IsEligibleTopLevel(hwnd)) handles.Add(hwnd);
                return true;
            }, IntPtr.Zero);

            IntPtr fg = Win32.GetAncestor(Win32.GetForegroundWindow(), 2);
            var list = new List<WindowInfo>();
            for (int i = 0; i < handles.Count; i++)
            {
                var info = DescribeWindow(handles[i], fg);
                if (info != null) list.Add(info);
            }
            return list;
        }

        public static IntPtr ParseWindowId(string raw)
        {
            long val;
            if (string.IsNullOrEmpty(raw) || !long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val) || val == 0)
                throw new NativeFailure("INVALID_ARGUMENT", "Invalid windowId: " + (raw ?? ""));
            IntPtr hwnd = new IntPtr(val);
            if (!Win32.IsWindow(hwnd))
                throw new NativeFailure("WINDOW_CHANGED", "Window handle is no longer valid; re-enumerate windows.");
            return hwnd;
        }
    }

    internal static class UiaEngine
    {
        private static readonly AutomationProperty[] CachedProperties = new AutomationProperty[]
        {
            AutomationElement.ControlTypeProperty,
            AutomationElement.NameProperty,
            AutomationElement.HelpTextProperty,
            AutomationElement.AutomationIdProperty,
            AutomationElement.IsEnabledProperty,
            AutomationElement.HasKeyboardFocusProperty,
            AutomationElement.IsPasswordProperty,
            AutomationElement.BoundingRectangleProperty,
            ValuePattern.ValueProperty,
            ValuePattern.IsReadOnlyProperty,
            RangeValuePattern.ValueProperty,
            RangeValuePattern.IsReadOnlyProperty,
            SelectionItemPattern.IsSelectedProperty,
            TogglePattern.ToggleStateProperty,
            ExpandCollapsePattern.ExpandCollapseStateProperty,
            AutomationElement.IsInvokePatternAvailableProperty,
            AutomationElement.IsTogglePatternAvailableProperty,
            AutomationElement.IsSelectionItemPatternAvailableProperty,
            AutomationElement.IsExpandCollapsePatternAvailableProperty,
            AutomationElement.IsValuePatternAvailableProperty,
            AutomationElement.IsRangeValuePatternAvailableProperty,
            AutomationElement.IsScrollItemPatternAvailableProperty,
            AutomationElement.IsScrollPatternAvailableProperty,
            AutomationElement.IsTransformPatternAvailableProperty,
            AutomationElement.IsWindowPatternAvailableProperty,
            AutomationElement.IsTextPatternAvailableProperty
        };

        private static string FormatRuntimeId(int[] ids)
        {
            if (ids == null || ids.Length == 0) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < ids.Length; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(ids[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string ControlTypeName(ControlType type)
        {
            if (type == null) return "Other";
            if (type == ControlType.Edit) return "Edit";
            if (type == ControlType.Document) return "Document";
            if (type == ControlType.Button) return "Button";
            if (type == ControlType.CheckBox) return "CheckBox";
            if (type == ControlType.RadioButton) return "RadioButton";
            if (type == ControlType.Text) return "Text";
            if (type == ControlType.Window) return "Window";
            if (type == ControlType.MenuBar) return "MenuBar";
            if (type == ControlType.Menu) return "Menu";
            if (type == ControlType.MenuItem) return "MenuItem";
            if (type == ControlType.ComboBox) return "ComboBox";
            if (type == ControlType.List) return "List";
            if (type == ControlType.ListItem) return "ListItem";
            if (type == ControlType.Tree) return "Tree";
            if (type == ControlType.TreeItem) return "TreeItem";
            if (type == ControlType.Tab) return "Tab";
            if (type == ControlType.TabItem) return "TabItem";
            if (type == ControlType.Slider) return "Slider";
            if (type == ControlType.Spinner) return "Spinner";
            if (type == ControlType.ScrollBar) return "ScrollBar";
            if (type == ControlType.Image) return "Image";
            if (type == ControlType.Hyperlink) return "Hyperlink";
            if (type == ControlType.Table) return "Table";
            if (type == ControlType.DataGrid) return "DataGrid";
            if (type == ControlType.Group) return "Group";
            if (type == ControlType.Pane) return "Pane";
            if (type == ControlType.ToolBar) return "ToolBar";
            if (type == ControlType.StatusBar) return "StatusBar";
            return "Other";
        }

        private static string Quote(string s)
        {
            if (s == null) return "\"\"";
            var sb = new StringBuilder("\"");
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static bool IsFlagTrue(AutomationElement el, AutomationProperty prop)
        {
            object v = el.GetCachedPropertyValue(prop, true);
            return v is bool && (bool)v;
        }

        private sealed class AncestorFrame
        {
            public string Rid;
            public string Line;
            public string Canonical;
            public ElementRef Ref;
            public bool Emitted;
        }

        private static string[] ParseFilterTerms(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return new string[0];
            string[] raw = filter.Split('|');
            var list = new List<string>();
            for (int i = 0; i < raw.Length; i++)
            {
                string t = raw[i].Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list.ToArray();
        }

        private static bool MatchesFilterTerms(string text, string[] terms)
        {
            if (terms == null || terms.Length == 0) return true;
            for (int i = 0; i < terms.Length; i++)
            {
                if (text.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        public static SnapshotState CaptureTree(IntPtr hwnd, int maxElements, int maxDepth, bool includeMenus, bool details, int offset, AutomationElement rootOverride, string filter, out bool truncated, out bool hasUnreadable)
        {
            Win32.RECT winRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                throw new NativeFailure("WINDOW_CHANGED", "Window geometry unavailable; window may be minimized or closed.");
            uint dpi = Win32.GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;

            var cache = new CacheRequest();
            cache.AutomationElementMode = AutomationElementMode.Full;
            cache.TreeScope = TreeScope.Element;
            for (int i = 0; i < CachedProperties.Length; i++) cache.Add(CachedProperties[i]);

            AutomationElement root;
            try
            {
                root = (rootOverride != null ? rootOverride : AutomationElement.FromHandle(hwnd)).GetUpdatedCache(cache);
            }
            catch (ElementNotAvailableException)
            {
                throw new NativeFailure("STALE_SNAPSHOT", "Window accessibility root is unavailable.");
            }

            if (offset < 0) offset = 0;
            string[] filterTerms = ParseFilterTerms(filter);
            bool hasFilter = filterTerms.Length > 0;
            var lines = new List<string>();
            var canonicalLines = new List<string>();
            var elements = new Dictionary<string, ElementRef>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var ancestorStack = new List<AncestorFrame>();
            int visitedTotal = 0;
            int matchedTotal = 0;
            int emittedCount = 0;
            bool isTruncated = false;
            bool unreadable = false;
            string firstTruncatedId = null;

            Action<AutomationElement, int, int> walk = null;
            walk = delegate(AutomationElement el, int depth, int indent)
            {
                if (emittedCount >= maxElements || depth >= maxDepth || (hasFilter && visitedTotal >= 15000))
                {
                    isTruncated = true;
                    if (firstTruncatedId == null)
                    {
                        try { firstTruncatedId = FormatRuntimeId(el.GetRuntimeId()); }
                        catch { }
                    }
                    return;
                }
                string rid;
                try
                {
                    rid = FormatRuntimeId(el.GetRuntimeId());
                }
                catch (ElementNotAvailableException)
                {
                    if (depth == 0) throw;
                    unreadable = true;
                    if (!hasFilter && visitedTotal >= offset)
                    {
                        string msg = new string(' ', indent * 2) + "[One child could not be read.]";
                        lines.Add(msg);
                        canonicalLines.Add(msg);
                    }
                    return;
                }
                visitedTotal++;
                if (string.IsNullOrEmpty(rid)) rid = "n" + visitedTotal.ToString(CultureInfo.InvariantCulture);
                if (!visited.Add(rid)) return;

                bool inWindow = hasFilter || visitedTotal > offset;

                string controlType = "Other";
                string name = "";
                string helpText = "";
                string autoId = "";
                bool isPassword = false;
                bool? enabled = null;
                bool? focused = null;
                bool? selected = null;
                bool? expanded = null;
                bool hasValue = false;
                string valueText = null;
                string valueWritable = null;
                var patterns = new List<string>();
                Rect bounds = Rect.Empty;
                bool retain = false;

                try
                {
                    controlType = ControlTypeName(el.GetCachedPropertyValue(AutomationElement.ControlTypeProperty, true) as ControlType);
                    if (inWindow)
                    {
                        name = (el.GetCachedPropertyValue(AutomationElement.NameProperty, true) as string) ?? "";
                        helpText = (el.GetCachedPropertyValue(AutomationElement.HelpTextProperty, true) as string) ?? "";
                        autoId = (el.GetCachedPropertyValue(AutomationElement.AutomationIdProperty, true) as string) ?? "";
                        isPassword = IsFlagTrue(el, AutomationElement.IsPasswordProperty);

                        object enObj = el.GetCachedPropertyValue(AutomationElement.IsEnabledProperty, true);
                        if (enObj is bool) enabled = (bool)enObj;
                        object focObj = el.GetCachedPropertyValue(AutomationElement.HasKeyboardFocusProperty, true);
                        if (focObj is bool) focused = (bool)focObj;
                        object selObj = el.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true);
                        if (selObj is bool) selected = (bool)selObj;
                        object expObj = el.GetCachedPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty, true);
                        if (expObj is ExpandCollapseState)
                        {
                            var st = (ExpandCollapseState)expObj;
                            if (st == ExpandCollapseState.Expanded) expanded = true;
                            else if (st == ExpandCollapseState.Collapsed) expanded = false;
                        }

                        if (IsFlagTrue(el, AutomationElement.IsInvokePatternAvailableProperty)) patterns.Add("Invoke");
                        if (IsFlagTrue(el, AutomationElement.IsTogglePatternAvailableProperty)) patterns.Add("Toggle");
                        if (IsFlagTrue(el, AutomationElement.IsSelectionItemPatternAvailableProperty)) patterns.Add("SelectionItem");
                        if (IsFlagTrue(el, AutomationElement.IsExpandCollapsePatternAvailableProperty)) patterns.Add("ExpandCollapse");
                        if (IsFlagTrue(el, AutomationElement.IsScrollItemPatternAvailableProperty)) patterns.Add("ScrollItem");
                        if (IsFlagTrue(el, AutomationElement.IsValuePatternAvailableProperty)) patterns.Add("Value");
                        if (IsFlagTrue(el, AutomationElement.IsRangeValuePatternAvailableProperty)) patterns.Add("RangeValue");
                        if (IsFlagTrue(el, AutomationElement.IsScrollPatternAvailableProperty)) patterns.Add("Scroll");
                        if (IsFlagTrue(el, AutomationElement.IsTransformPatternAvailableProperty)) patterns.Add("Transform");
                        if (IsFlagTrue(el, AutomationElement.IsWindowPatternAvailableProperty)) patterns.Add("Window");
                        if (IsFlagTrue(el, AutomationElement.IsTextPatternAvailableProperty)) patterns.Add("Text");

                        if (IsFlagTrue(el, AutomationElement.IsValuePatternAvailableProperty))
                        {
                            hasValue = true;
                            if (!isPassword)
                            {
                                valueText = el.GetCachedPropertyValue(ValuePattern.ValueProperty, true) as string;
                                if (valueText != null && valueText.Length > 500) valueText = valueText.Substring(0, 500) + "...";
                            }
                            else valueText = "[REDACTED_PASSWORD]";
                            object ro = el.GetCachedPropertyValue(ValuePattern.IsReadOnlyProperty, true);
                            valueWritable = (ro is bool) ? (((bool)ro) ? "false" : "true") : "unknown";
                        }
                        else if (IsFlagTrue(el, AutomationElement.IsRangeValuePatternAvailableProperty))
                        {
                            hasValue = true;
                            object rv = el.GetCachedPropertyValue(RangeValuePattern.ValueProperty, true);
                            if (rv is double) valueText = ((double)rv).ToString("G", CultureInfo.InvariantCulture);
                            object ro = el.GetCachedPropertyValue(RangeValuePattern.IsReadOnlyProperty, true);
                            valueWritable = (ro is bool) ? (((bool)ro) ? "false" : "true") : "unknown";
                        }
                        else
                        {
                            object tg = el.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true);
                            if (tg is ToggleState)
                            {
                                hasValue = true;
                                var ts = (ToggleState)tg;
                                valueText = ts == ToggleState.Indeterminate ? "mixed" : (ts == ToggleState.On ? "true" : "false");
                            }
                        }

                        object bObj = el.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty, true);
                        if (bObj is Rect) bounds = (Rect)bObj;

                        retain = (controlType != "Group" && controlType != "Pane" && controlType != "Other")
                            || name.Length > 0 || helpText.Length > 0 || autoId.Length > 0
                            || hasValue || patterns.Count > 0
                            || enabled == false || focused == true || selected.HasValue || expanded.HasValue;
                    }
                }
                catch (ElementNotAvailableException)
                {
                    if (depth == 0) throw;
                    unreadable = true;
                    if (inWindow)
                    {
                        string msg = new string(' ', indent * 2) + "[One child could not be read.]";
                        lines.Add(msg);
                        canonicalLines.Add(msg);
                    }
                    return;
                }

                AncestorFrame pushedAncestor = null;
                if (inWindow && retain)
                {
                    var row = new StringBuilder("- [");
                    row.Append(rid).Append("] ").Append(controlType);
                    if (isPassword) row.Append(" password");
                    if (enabled == false) row.Append(" disabled");
                    if (focused == true) row.Append(" focused");
                    if (selected.HasValue) row.Append(selected.Value ? " selected=true" : " selected=false");
                    if (expanded.HasValue) row.Append(expanded.Value ? " expanded=true" : " expanded=false");
                    if (valueWritable != null) row.Append(" valueWritable=").Append(valueWritable);
                    if (name.Length > 0) row.Append(' ').Append(Quote(name.Length > 200 ? name.Substring(0, 200) + "..." : name));
                    if (hasValue) row.Append(" = ").Append(valueText != null ? Quote(valueText) : "unavailable");
                    if (helpText.Length > 0) row.Append(" helpText=").Append(Quote(helpText.Length > 120 ? helpText.Substring(0, 120) + "..." : helpText));
                    if (autoId.Length > 0) row.Append(" automationId=").Append(Quote(autoId));
                    if (patterns.Count > 0)
                    {
                        row.Append(" patterns=[");
                        for (int p = 0; p < patterns.Count; p++)
                        {
                            if (p > 0) row.Append(", ");
                            row.Append(Quote(patterns[p]));
                        }
                        row.Append(']');
                    }
                    string prefix = new string(' ', indent * 2);
                    string canonical = prefix + row.ToString();

                    bool hasCenter = !bounds.IsEmpty && !double.IsInfinity(bounds.Width) && !double.IsInfinity(bounds.Height) && bounds.Width > 0 && bounds.Height > 0;
                    double cx = 0, cy = 0;
                    if (hasCenter)
                    {
                        cx = bounds.X + bounds.Width / 2.0 - winRect.Left;
                        cy = bounds.Y + bounds.Height / 2.0 - winRect.Top;
                        if (details)
                        {
                            row.AppendFormat(CultureInfo.InvariantCulture, " bounds=[{0:0},{1:0},{2:0},{3:0}]",
                                bounds.X - winRect.Left, bounds.Y - winRect.Top, bounds.Width, bounds.Height);
                        }
                    }

                    string fullLine = prefix + row.ToString();
                    bool isInteractive = (enabled != false) && hasCenter && (
                        controlType == "Button" || controlType == "Edit" || controlType == "CheckBox" ||
                        controlType == "RadioButton" || controlType == "ComboBox" || controlType == "Hyperlink" ||
                        controlType == "MenuItem" || controlType == "TabItem" || controlType == "ListItem" ||
                        controlType == "TreeItem" || controlType == "Slider" || controlType == "Spinner" ||
                        controlType == "SplitButton" || controlType == "DataItem" ||
                        patterns.Contains("Invoke") || patterns.Contains("Value") || patterns.Contains("Toggle") ||
                        patterns.Contains("SelectionItem") || patterns.Contains("ExpandCollapse") || patterns.Contains("RangeValue")
                    );
                    var elRef = new ElementRef
                    {
                        Element = el,
                        WindowHandle = hwnd,
                        HasCenter = hasCenter,
                        CenterX = cx,
                        CenterY = cy,
                        BoundsX = hasCenter ? (bounds.X - winRect.Left) : 0,
                        BoundsY = hasCenter ? (bounds.Y - winRect.Top) : 0,
                        BoundsW = hasCenter ? bounds.Width : 0,
                        BoundsH = hasCenter ? bounds.Height : 0,
                        IsInteractive = isInteractive,
                        Name = name,
                        ControlType = controlType
                    };

                    if (!hasFilter)
                    {
                        emittedCount++;
                        elements[rid] = elRef;
                        lines.Add(fullLine);
                        canonicalLines.Add(canonical);
                    }
                    else
                    {
                        bool matched = MatchesFilterTerms(canonical, filterTerms);
                        var frame = new AncestorFrame
                        {
                            Rid = rid,
                            Line = fullLine,
                            Canonical = canonical,
                            Ref = elRef,
                            Emitted = false
                        };
                        if (matched)
                        {
                            matchedTotal++;
                            if (matchedTotal > offset)
                            {
                                // Flush un-emitted ancestor chain for readable hierarchy context.
                                for (int a = 0; a < ancestorStack.Count; a++)
                                {
                                    var anc = ancestorStack[a];
                                    if (!anc.Emitted)
                                    {
                                        anc.Emitted = true;
                                        elements[anc.Rid] = anc.Ref;
                                        lines.Add(anc.Line);
                                        canonicalLines.Add(anc.Canonical);
                                    }
                                }
                                frame.Emitted = true;
                                emittedCount++;
                                elements[rid] = elRef;
                                lines.Add(fullLine);
                                canonicalLines.Add(canonical);
                            }
                        }
                        ancestorStack.Add(frame);
                        pushedAncestor = frame;
                    }
                }
                else if (inWindow && !hasFilter)
                {
                    emittedCount++;
                }

                try
                {
                    if (!includeMenus && controlType == "Menu")
                    {
                        if (inWindow && !hasFilter)
                        {
                            string msg = new string(' ', (indent + 1) * 2) + "[menu contents omitted; pass includeMenus=true]";
                            lines.Add(msg);
                            canonicalLines.Add(msg);
                        }
                        return;
                    }

                    int childIndent = indent + (retain ? 1 : 0);
                    AutomationElement child;
                    try { child = TreeWalker.ControlViewWalker.GetFirstChild(el, cache); }
                    catch (ElementNotAvailableException)
                    {
                        unreadable = true;
                        if (inWindow && !hasFilter)
                        {
                            string msg = new string(' ', childIndent * 2) + "[Child list incomplete.]";
                            lines.Add(msg);
                            canonicalLines.Add(msg);
                        }
                        return;
                    }
                    if (child != null && depth + 1 >= maxDepth)
                    {
                        isTruncated = true;
                        if (firstTruncatedId == null) firstTruncatedId = rid;
                        return;
                    }
                    while (child != null)
                    {
                        AutomationElement current = child;
                        walk(current, depth + 1, childIndent);
                        if (emittedCount >= maxElements || (hasFilter && visitedTotal >= 15000))
                        {
                            isTruncated = true;
                            if (firstTruncatedId == null)
                            {
                                try
                                {
                                    AutomationElement nextSib = TreeWalker.ControlViewWalker.GetNextSibling(current);
                                    if (nextSib != null) firstTruncatedId = FormatRuntimeId(nextSib.GetRuntimeId());
                                }
                                catch { }
                            }
                            return;
                        }
                        try { child = TreeWalker.ControlViewWalker.GetNextSibling(current, cache); }
                        catch (ElementNotAvailableException)
                        {
                            unreadable = true;
                            if (inWindow && !hasFilter)
                            {
                                string msg = new string(' ', childIndent * 2) + "[Child list incomplete.]";
                                lines.Add(msg);
                                canonicalLines.Add(msg);
                            }
                            return;
                        }
                    }
                }
                finally
                {
                    if (pushedAncestor != null && ancestorStack.Count > 0)
                        ancestorStack.RemoveAt(ancestorStack.Count - 1);
                }
            };

            walk(root, 0, 0);

            int totalElements = visitedTotal;
            bool totalExact = !isTruncated;
            int? nextOffset = null;
            if (isTruncated)
            {
                nextOffset = offset + emittedCount;
                // Quick bounded count of total tree size (max 350ms or 15000 nodes) so caller knows how big the UI is.
                var countSw = Stopwatch.StartNew();
                int counted = 0;
                bool capped = false;
                Action<AutomationElement, int> countWalk = null;
                countWalk = delegate(AutomationElement el, int d)
                {
                    if (counted >= 15000 || countSw.ElapsedMilliseconds > 350)
                    {
                        capped = true;
                        return;
                    }
                    counted++;
                    if (d + 1 >= maxDepth) return;
                    AutomationElement ch;
                    try { ch = TreeWalker.ControlViewWalker.GetFirstChild(el); }
                    catch { return; }
                    while (ch != null)
                    {
                        countWalk(ch, d + 1);
                        if (capped) return;
                        try { ch = TreeWalker.ControlViewWalker.GetNextSibling(ch); }
                        catch { return; }
                    }
                };
                try { countWalk(root, 0); }
                catch { capped = true; }
                totalElements = Math.Max(visitedTotal, counted);
                totalExact = !capped;

                string truncLine = string.Format(
                    "[truncated: returned={0}, total={1}{2}, offset={3}, nextOffset={4}, maxElements={5}, maxDepth={6}{7}]",
                    elements.Count,
                    totalElements,
                    totalExact ? "" : "+",
                    offset,
                    nextOffset.Value,
                    maxElements,
                    maxDepth,
                    !string.IsNullOrEmpty(firstTruncatedId) ? ", resumeFromElementId=\"" + firstTruncatedId + "\"" : "");
                lines.Add(truncLine);
                canonicalLines.Add(truncLine);
            }

            truncated = isTruncated;
            hasUnreadable = unreadable;
            return new SnapshotState
            {
                SnapshotId = Guid.NewGuid().ToString("N"),
                WindowHandle = hwnd,
                Bounds = winRect,
                Dpi = dpi,
                Details = details,
                Filter = hasFilter ? filter.Trim() : null,
                MatchedCount = hasFilter ? matchedTotal : elements.Count,
                Lines = lines,
                CanonicalLines = canonicalLines,
                Elements = elements,
                VisitedCount = visitedTotal,
                TotalElements = totalElements,
                TotalElementsExact = totalExact,
                Offset = offset,
                NextOffset = nextOffset,
                ResumeFromElementId = firstTruncatedId
            };
        }

        public static string FormatDiff(List<string> previous, List<string> current)
        {
            if (previous == null || previous.Count == 0) return string.Join("\n", current.ToArray());
            var prevSet = new HashSet<string>(previous, StringComparer.Ordinal);
            var currSet = new HashSet<string>(current, StringComparer.Ordinal);
            var diff = new List<string>();
            for (int i = 0; i < current.Count; i++)
            {
                if (!prevSet.Contains(current[i])) diff.Add("+ " + current[i]);
            }
            for (int i = 0; i < previous.Count; i++)
            {
                if (!currSet.Contains(previous[i])) diff.Add("- " + previous[i]);
            }
            if (diff.Count == 0) return "[No accessibility tree changes since previous snapshot.]";
            string diffText = string.Join("\n", diff.ToArray());
            string fullText = string.Join("\n", current.ToArray());
            if (diff.Count > 80 || diffText.Length >= fullText.Length)
                return "Diff too large. Showing the current tree instead.\n" + fullText;
            return diffText;
        }

        public static List<string> ListActions(AutomationElement el)
        {
            var actions = new List<string>();
            var patterns = el.GetSupportedPatterns();
            for (int i = 0; i < patterns.Length; i++)
            {
                var p = patterns[i];
                if (p == InvokePattern.Pattern) actions.Add("Invoke.Invoke");
                else if (p == TogglePattern.Pattern) actions.Add("Toggle.Toggle");
                else if (p == SelectionItemPattern.Pattern)
                {
                    actions.Add("SelectionItem.Select");
                    actions.Add("SelectionItem.AddToSelection");
                    actions.Add("SelectionItem.RemoveFromSelection");
                }
                else if (p == ExpandCollapsePattern.Pattern)
                {
                    actions.Add("ExpandCollapse.Expand");
                    actions.Add("ExpandCollapse.Collapse");
                }
                else if (p == ScrollItemPattern.Pattern) actions.Add("ScrollItem.ScrollIntoView");
                else if (p == ValuePattern.Pattern) actions.Add("Value.SetValue");
                else if (p == RangeValuePattern.Pattern) actions.Add("RangeValue.SetValue");
                else if (p == ScrollPattern.Pattern)
                {
                    actions.Add("Scroll.ScrollVertical");
                    actions.Add("Scroll.ScrollHorizontal");
                    actions.Add("Scroll.SetScrollPercent");
                }
                else if (p == WindowPattern.Pattern)
                {
                    actions.Add("Window.SetWindowVisualState");
                    actions.Add("Window.Close");
                }
                else if (p == TransformPattern.Pattern)
                {
                    actions.Add("Transform.Move");
                    actions.Add("Transform.Resize");
                }
            }
            return actions;
        }

        public static bool InvokeDefault(AutomationElement el)
        {
            if (el == null) throw new NativeFailure("ELEMENT_GONE", "Target control is no longer available.");
            if (!el.Current.IsEnabled) throw new NativeFailure("ELEMENT_DISABLED", "Target control is disabled.");
            object p;
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return true; }
            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) { ((SelectionItemPattern)p).Select(); return true; }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out p)) { ((TogglePattern)p).Toggle(); return true; }
            if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
            {
                var ec = (ExpandCollapsePattern)p;
                if (ec.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) ec.Expand();
                else ec.Collapse();
                return true;
            }
            return false;
        }

        public static bool TryReadValue(AutomationElement el, out string value)
        {
            value = null;
            try
            {
                object p;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out p))
                {
                    value = ((ValuePattern)p).Current.Value ?? "";
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static void SetValue(AutomationElement el, object val)
        {
            object p;
            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out p))
            {
                var vp = (ValuePattern)p;
                if (vp.Current.IsReadOnly) throw new NativeFailure("UNSUPPORTED", "Control value is read-only.");
                vp.SetValue(Convert.ToString(val, CultureInfo.InvariantCulture) ?? "");
                return;
            }
            if (el.TryGetCurrentPattern(RangeValuePattern.Pattern, out p))
            {
                var rp = (RangeValuePattern)p;
                if (rp.Current.IsReadOnly) throw new NativeFailure("UNSUPPORTED", "Control range value is read-only.");
                double num = Convert.ToDouble(val, CultureInfo.InvariantCulture);
                if (num < rp.Current.Minimum || num > rp.Current.Maximum)
                    throw new NativeFailure("INVALID_ARGUMENT", "Value out of control range.");
                rp.SetValue(num);
                return;
            }
            throw new NativeFailure("UNSUPPORTED", "Control does not support ValuePattern or RangeValuePattern.");
        }

        public static void PerformAction(AutomationElement el, string action, object argument)
        {
            object p;
            switch (action)
            {
                case "Invoke.Invoke":
                    if (!el.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "InvokePattern unavailable.");
                    ((InvokePattern)p).Invoke();
                    return;
                case "Toggle.Toggle":
                    if (!el.TryGetCurrentPattern(TogglePattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "TogglePattern unavailable.");
                    ((TogglePattern)p).Toggle();
                    return;
                case "SelectionItem.Select":
                    if (!el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "SelectionItemPattern unavailable.");
                    ((SelectionItemPattern)p).Select();
                    return;
                case "SelectionItem.AddToSelection":
                    if (!el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "SelectionItemPattern unavailable.");
                    ((SelectionItemPattern)p).AddToSelection();
                    return;
                case "SelectionItem.RemoveFromSelection":
                    if (!el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "SelectionItemPattern unavailable.");
                    ((SelectionItemPattern)p).RemoveFromSelection();
                    return;
                case "ExpandCollapse.Expand":
                    if (!el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "ExpandCollapsePattern unavailable.");
                    ((ExpandCollapsePattern)p).Expand();
                    return;
                case "ExpandCollapse.Collapse":
                    if (!el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "ExpandCollapsePattern unavailable.");
                    ((ExpandCollapsePattern)p).Collapse();
                    return;
                case "ScrollItem.ScrollIntoView":
                    if (!el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "ScrollItemPattern unavailable.");
                    ((ScrollItemPattern)p).ScrollIntoView();
                    return;
                case "Value.SetValue":
                    SetValue(el, argument);
                    return;
                case "RangeValue.SetValue":
                    SetValue(el, argument);
                    return;
                case "Scroll.ScrollVertical":
                    if (!el.TryGetCurrentPattern(ScrollPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "ScrollPattern unavailable.");
                    ((ScrollPattern)p).ScrollVertical((ScrollAmount)Enum.Parse(typeof(ScrollAmount), Convert.ToString(argument)));
                    return;
                case "Scroll.ScrollHorizontal":
                    if (!el.TryGetCurrentPattern(ScrollPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "ScrollPattern unavailable.");
                    ((ScrollPattern)p).ScrollHorizontal((ScrollAmount)Enum.Parse(typeof(ScrollAmount), Convert.ToString(argument)));
                    return;
                case "Window.Close":
                    if (!el.TryGetCurrentPattern(WindowPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "WindowPattern unavailable.");
                    ((WindowPattern)p).Close();
                    return;
                case "Window.SetWindowVisualState":
                    if (!el.TryGetCurrentPattern(WindowPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "WindowPattern unavailable.");
                    ((WindowPattern)p).SetWindowVisualState((WindowVisualState)Enum.Parse(typeof(WindowVisualState), Convert.ToString(argument)));
                    return;
                case "Transform.Move":
                    if (!el.TryGetCurrentPattern(TransformPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "TransformPattern unavailable.");
                    var mv = argument as IDictionary<string, object>;
                    if (mv == null) throw new NativeFailure("INVALID_ARGUMENT", "Transform.Move expects { x, y }.");
                    ((TransformPattern)p).Move(Convert.ToDouble(mv["x"], CultureInfo.InvariantCulture), Convert.ToDouble(mv["y"], CultureInfo.InvariantCulture));
                    return;
                case "Transform.Resize":
                    if (!el.TryGetCurrentPattern(TransformPattern.Pattern, out p)) throw new NativeFailure("UNSUPPORTED", "TransformPattern unavailable.");
                    var rs = argument as IDictionary<string, object>;
                    if (rs == null) throw new NativeFailure("INVALID_ARGUMENT", "Transform.Resize expects { width, height }.");
                    ((TransformPattern)p).Resize(Convert.ToDouble(rs["width"], CultureInfo.InvariantCulture), Convert.ToDouble(rs["height"], CultureInfo.InvariantCulture));
                    return;
                default:
                    throw new NativeFailure("UNSUPPORTED", "Unsupported UIA action: " + action);
            }
        }
    }

    internal static class CaptureEngine
    {
        private static bool LooksBlank(Bitmap bmp)
        {
            int stepX = Math.Max(1, bmp.Width / 24);
            int stepY = Math.Max(1, bmp.Height / 24);
            int firstArgb = bmp.GetPixel(0, 0).ToArgb();
            int nonZeroAlpha = 0;
            for (int y = 0; y < bmp.Height; y += stepY)
            {
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.A > 0) nonZeroAlpha++;
                    if (c.ToArgb() != firstArgb) return false;
                }
            }
            return nonZeroAlpha == 0 || (firstArgb & 0x00FFFFFF) == 0;
        }

        private static Bitmap DownscaleIfNeeded(Bitmap src, int maxLongEdge)
        {
            if (maxLongEdge <= 0) return src;
            int maxDim = Math.Max(src.Width, src.Height);
            if (maxDim <= maxLongEdge) return src;
            double scale = (double)maxLongEdge / (double)maxDim;
            int w = Math.Max(1, (int)Math.Round(src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(src.Height * scale));
            var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            src.Dispose();
            return dst;
        }

        private sealed class SomCandidate
        {
            public string ElementId;
            public ElementRef Ref;
        }

        private static List<Dictionary<string, object>> DrawSomOverlay(Bitmap bmp, int windowWidth, int windowHeight, SnapshotState snap)
        {
            var marks = new List<Dictionary<string, object>>();
            if (snap == null || snap.Elements == null || snap.Elements.Count == 0) return marks;

            var candidates = new List<SomCandidate>();
            foreach (var kv in snap.Elements)
            {
                var er = kv.Value;
                if (er == null || !er.IsInteractive || !er.HasCenter) continue;
                if (er.BoundsW < 6 || er.BoundsH < 6) continue;
                if (er.BoundsW >= windowWidth * 0.96 && er.BoundsH >= windowHeight * 0.96) continue;
                if (er.BoundsX + er.BoundsW <= 1 || er.BoundsY + er.BoundsH <= 1) continue;
                if (er.BoundsX >= windowWidth - 1 || er.BoundsY >= windowHeight - 1) continue;
                candidates.Add(new SomCandidate { ElementId = kv.Key, Ref = er });
            }

            candidates.Sort(delegate(SomCandidate a, SomCandidate b)
            {
                int rowA = (int)Math.Round(a.Ref.BoundsY / 14.0);
                int rowB = (int)Math.Round(b.Ref.BoundsY / 14.0);
                int cmp = rowA.CompareTo(rowB);
                if (cmp != 0) return cmp;
                return a.Ref.BoundsX.CompareTo(b.Ref.BoundsX);
            });

            // Deduplicate nearly-identical overlapping boxes (within 4px).
            var picked = new List<SomCandidate>();
            for (int i = 0; i < candidates.Count && picked.Count < 120; i++)
            {
                var c = candidates[i];
                bool dup = false;
                for (int j = 0; j < picked.Count; j++)
                {
                    var p = picked[j].Ref;
                    if (Math.Abs(p.BoundsX - c.Ref.BoundsX) <= 4 && Math.Abs(p.BoundsY - c.Ref.BoundsY) <= 4
                        && Math.Abs(p.BoundsW - c.Ref.BoundsW) <= 6 && Math.Abs(p.BoundsH - c.Ref.BoundsH) <= 6)
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup) picked.Add(c);
            }

            double scaleX = (double)bmp.Width / (double)Math.Max(1, windowWidth);
            double scaleY = (double)bmp.Height / (double)Math.Max(1, windowHeight);

            Color[] palette = new Color[]
            {
                Color.FromArgb(235, 37, 99, 235),   // blue
                Color.FromArgb(235, 219, 39, 119),  // pink
                Color.FromArgb(235, 5, 150, 105),   // emerald
                Color.FromArgb(235, 217, 119, 6),   // amber
                Color.FromArgb(235, 124, 58, 237),  // purple
                Color.FromArgb(235, 220, 38, 38)    // red
            };

            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point))
            using (var whiteBrush = new SolidBrush(Color.White))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                for (int i = 0; i < picked.Count; i++)
                {
                    int markId = i + 1;
                    var item = picked[i];
                    var er = item.Ref;
                    Color accent = palette[i % palette.Length];

                    float rx = (float)Math.Max(0, Math.Min(bmp.Width - 2, er.BoundsX * scaleX));
                    float ry = (float)Math.Max(0, Math.Min(bmp.Height - 2, er.BoundsY * scaleY));
                    float rw = (float)Math.Max(2, Math.Min(bmp.Width - rx - 1, er.BoundsW * scaleX));
                    float rh = (float)Math.Max(2, Math.Min(bmp.Height - ry - 1, er.BoundsH * scaleY));

                    using (var pen = new Pen(accent, 2.0f))
                    using (var tagBrush = new SolidBrush(accent))
                    {
                        g.DrawRectangle(pen, rx, ry, rw, rh);
                        string tag = markId.ToString(CultureInfo.InvariantCulture);
                        SizeF sz = g.MeasureString(tag, font);
                        float tw = Math.Max(16f, sz.Width + 4f);
                        float th = Math.Max(14f, sz.Height);
                        float tx = rx;
                        float ty = ry >= th ? (ry - th) : ry;
                        if (tx + tw > bmp.Width - 1) tx = Math.Max(0, bmp.Width - tw - 1);
                        if (ty + th > bmp.Height - 1) ty = Math.Max(0, bmp.Height - th - 1);
                        g.FillRectangle(tagBrush, tx, ty, tw, th);
                        g.DrawString(tag, font, whiteBrush, tx + 2f, ty + 0.5f);
                    }

                    marks.Add(new Dictionary<string, object>
                    {
                        { "id", markId },
                        { "elementId", item.ElementId },
                        { "controlType", er.ControlType ?? "" },
                        { "name", er.Name ?? "" },
                        { "x", (int)Math.Round(er.CenterX) },
                        { "y", (int)Math.Round(er.CenterY) },
                        { "bounds", new int[] {
                            (int)Math.Round(er.BoundsX),
                            (int)Math.Round(er.BoundsY),
                            (int)Math.Round(er.BoundsW),
                            (int)Math.Round(er.BoundsH)
                        } }
                    });
                }
            }
            return marks;
        }

        private static bool IsDpiUnawareWindow(IntPtr hwnd)
        {
            try
            {
                IntPtr ctx = Win32.GetWindowDpiAwarenessContext(hwnd);
                if (ctx == IntPtr.Zero) return false;
                // DPI_AWARENESS_UNAWARE == 0
                return Win32.GetAwarenessFromDpiAwarenessContext(ctx) == 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool StripLooksBlack(Bitmap bmp, int startX, int startY, int endX, int endY)
        {
            int sx = Math.Max(0, startX);
            int sy = Math.Max(0, startY);
            int ex = Math.Min(bmp.Width - 1, endX);
            int ey = Math.Min(bmp.Height - 1, endY);
            if (ex <= sx || ey <= sy) return false;
            int stepX = Math.Max(1, (ex - sx) / 8);
            int stepY = Math.Max(1, (ey - sy) / 8);
            for (int y = sy; y <= ey; y += stepY)
            {
                for (int x = sx; x <= ex; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R > 3 || c.G > 3 || c.B > 3) return false;
                }
            }
            return true;
        }

        private static uint GetMonitorDpi(IntPtr hwnd)
        {
            try
            {
                IntPtr mon = Win32.MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                if (mon != IntPtr.Zero)
                {
                    uint dx, dy;
                    if (Win32.GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx >= 96)
                        return dx;
                }
            }
            catch { }
            uint fallback = Win32.GetDpiForWindow(hwnd);
            return fallback >= 96 ? fallback : 96u;
        }

        private static Bitmap NormalizeDpiUnawareCapture(IntPtr hwnd, Bitmap fullBmp, Win32.RECT fullRect, Win32.RECT visibleRect)
        {
            uint dpi = GetMonitorDpi(hwnd);
            if (dpi > 96 && IsDpiUnawareWindow(hwnd))
            {
                double scale = dpi / 96.0;
                int logW = (int)Math.Round(fullRect.Width / scale);
                int logH = (int)Math.Round(fullRect.Height / scale);
                if (logW > 20 && logH > 20 && logW < fullBmp.Width - 8 && logH < fullBmp.Height - 8)
                {
                    // Confirm PrintWindow painted only the logical 96-DPI top-left region (black margins outside).
                    if (StripLooksBlack(fullBmp, logW + 6, 4, fullBmp.Width - 4, fullBmp.Height - 4)
                        && StripLooksBlack(fullBmp, 4, logH + 6, fullBmp.Width - 4, fullBmp.Height - 4))
                    {
                        double insetL = Math.Max(0, (visibleRect.Left - fullRect.Left) / scale);
                        double insetT = Math.Max(0, (visibleRect.Top - fullRect.Top) / scale);
                        double srcW = Math.Max(1, Math.Min(logW - insetL, visibleRect.Width / scale));
                        double srcH = Math.Max(1, Math.Min(logH - insetT, visibleRect.Height / scale));
                        var stretched = new Bitmap(visibleRect.Width, visibleRect.Height, PixelFormat.Format32bppArgb);
                        using (var g = Graphics.FromImage(stretched))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(
                                fullBmp,
                                new RectangleF(0, 0, visibleRect.Width, visibleRect.Height),
                                new RectangleF((float)insetL, (float)insetT, (float)srcW, (float)srcH),
                                GraphicsUnit.Pixel);
                        }
                        return stretched;
                    }
                }
            }

            int cropX = Math.Max(0, visibleRect.Left - fullRect.Left);
            int cropY = Math.Max(0, visibleRect.Top - fullRect.Top);
            int cropW = Math.Min(visibleRect.Width, fullRect.Width - cropX);
            int cropH = Math.Min(visibleRect.Height, fullRect.Height - cropY);
            if (cropW <= 0 || cropH <= 0) return null;
            return fullBmp.Clone(new Rectangle(cropX, cropY, cropW, cropH), PixelFormat.Format32bppArgb);
        }

        public static Dictionary<string, object> CaptureWindow(IntPtr hwnd, string outputPath, int maxLongEdge)
        {
            return CaptureWindow(hwnd, outputPath, maxLongEdge, null);
        }

        public static Dictionary<string, object> CaptureWindow(IntPtr hwnd, string outputPath, int maxLongEdge, SnapshotState somSnap)
        {
            DesktopSession.RequireInteractive();
            if (Win32.IsIconic(hwnd))
                throw new NativeFailure("WINDOW_MINIMIZED", "Cannot capture a minimized window; restore it first with window_show.");

            Win32.RECT fullRect;
            if (!Win32.GetWindowRect(hwnd, out fullRect) || fullRect.Width <= 0 || fullRect.Height <= 0)
                throw new NativeFailure("WINDOW_CHANGED", "Window bounds are invalid.");

            Win32.RECT visibleRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out visibleRect))
                visibleRect = fullRect;

            Bitmap captured = null;
            string captureMethod = "print-window";

            try
            {
                uint[] printFlags = new uint[] { Win32.PW_RENDERFULLCONTENT, 0u };
                for (int fi = 0; fi < printFlags.Length && captured == null; fi++)
                {
                    using (var fullBmp = new Bitmap(fullRect.Width, fullRect.Height, PixelFormat.Format32bppArgb))
                    {
                        bool ok;
                        using (var g = Graphics.FromImage(fullBmp))
                        {
                            g.Clear(Color.Black);
                            IntPtr hdc = g.GetHdc();
                            try { ok = Win32.PrintWindow(hwnd, hdc, printFlags[fi]); }
                            finally { g.ReleaseHdc(hdc); }
                        }
                        if (ok)
                        {
                            var candidate = NormalizeDpiUnawareCapture(hwnd, fullBmp, fullRect, visibleRect);
                            if (candidate != null)
                            {
                                if (LooksBlank(candidate) && WindowDiscovery.IsOnScreen(hwnd))
                                {
                                    candidate.Dispose();
                                }
                                else
                                {
                                    captured = candidate;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                if (captured != null) { captured.Dispose(); captured = null; }
            }

            if (captured == null)
            {
                if (!WindowDiscovery.IsOnScreen(hwnd))
                    throw new NativeFailure("CAPTURE_FAILED", "PrintWindow returned an empty frame and the window is not visible on screen.");
                if (IsWindowObscured(hwnd, visibleRect))
                    throw new NativeFailure("WINDOW_OBSCURED", "Target window is covered by another window and PrintWindow returned a blank frame; refusing CopyFromScreen fallback to avoid capturing the wrong window.");
                captureMethod = "copy-from-screen";
                captured = new Bitmap(visibleRect.Width, visibleRect.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(captured))
                {
                    g.CopyFromScreen(visibleRect.Left, visibleRect.Top, 0, 0, new System.Drawing.Size(visibleRect.Width, visibleRect.Height));
                }
            }

            int windowWidth = captured.Width;
            int windowHeight = captured.Height;
            captured = DownscaleIfNeeded(captured, maxLongEdge);
            try
            {
                List<Dictionary<string, object>> somMarks = null;
                if (somSnap != null)
                {
                    somMarks = DrawSomOverlay(captured, windowWidth, windowHeight, somSnap);
                }

                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                captured.Save(outputPath, ImageFormat.Png);

                var result = new Dictionary<string, object>
                {
                    { "path", outputPath },
                    { "mimeType", "image/png" },
                    { "captureMethod", captureMethod },
                    { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) },
                    { "pixelWidth", captured.Width },
                    { "pixelHeight", captured.Height },
                    { "windowWidth", windowWidth },
                    { "windowHeight", windowHeight },
                    { "scaleX", (double)windowWidth / (double)captured.Width },
                    { "scaleY", (double)windowHeight / (double)captured.Height },
                    { "bounds", new Dictionary<string, object> {
                        { "x", visibleRect.Left }, { "y", visibleRect.Top },
                        { "width", visibleRect.Width }, { "height", visibleRect.Height }
                    }}
                };
                if (somSnap != null)
                {
                    result["som"] = true;
                    result["snapshotId"] = somSnap.SnapshotId;
                    result["somCount"] = somMarks != null ? somMarks.Count : 0;
                    result["somMarks"] = somMarks ?? new List<Dictionary<string, object>>();
                }
                return result;
            }
            finally
            {
                captured.Dispose();
            }
        }

        private static bool IsWindowObscured(IntPtr hwnd, Win32.RECT visibleRect)
        {
            if (visibleRect.Width <= 4 || visibleRect.Height <= 4) return false;
            double[] fracs = new double[] { 0.5, 0.2, 0.8 };
            for (int i = 0; i < fracs.Length; i++)
            {
                for (int j = 0; j < fracs.Length; j++)
                {
                    if ((i == 0) != (j == 0)) continue; // center + 4 inset corners = 5 sample points
                    var pt = new Win32.POINT
                    {
                        X = visibleRect.Left + (int)Math.Round(visibleRect.Width * fracs[i]),
                        Y = visibleRect.Top + (int)Math.Round(visibleRect.Height * fracs[j])
                    };
                    IntPtr hit = Win32.WindowFromPoint(pt);
                    if (hit == IntPtr.Zero) return true;
                    IntPtr top = Win32.GetAncestor(hit, 2);
                    if (top != hwnd) return true;
                }
            }
            return false;
        }

        public static Dictionary<string, object> CaptureScreen(string outputPath, int maxLongEdge)
        {
            DesktopSession.RequireInteractive();
            int left = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN);
            int top = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
            int width = Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN);
            int height = Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN);
            if (width <= 0 || height <= 0)
                throw new NativeFailure("SESSION_LOCKED", "Virtual desktop bounds unavailable.");

            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height));
            }
            bmp = DownscaleIfNeeded(bmp, maxLongEdge);
            try
            {
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                bmp.Save(outputPath, ImageFormat.Png);
                return new Dictionary<string, object>
                {
                    { "path", outputPath },
                    { "mimeType", "image/png" },
                    { "captureMethod", "virtual-screen" },
                    { "pixelWidth", bmp.Width },
                    { "pixelHeight", bmp.Height },
                    { "windowWidth", width },
                    { "windowHeight", height },
                    { "scaleX", (double)width / (double)bmp.Width },
                    { "scaleY", (double)height / (double)bmp.Height },
                    { "bounds", new Dictionary<string, object> {
                        { "x", left }, { "y", top }, { "width", width }, { "height", height }
                    }}
                };
            }
            finally
            {
                bmp.Dispose();
            }
        }
    }

    internal sealed class InputEngine
    {
        private readonly List<HeldInputEntry> _held = new List<HeldInputEntry>();
        private static readonly UIntPtr AgentTag = new UIntPtr(0x41475943); // "AGYC"

        private static Win32.INPUT MakeKeyInput(ushort vk, ushort scan, uint flags)
        {
            var inp = new Win32.INPUT();
            inp.type = Win32.INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = scan;
            inp.u.ki.dwFlags = flags;
            inp.u.ki.dwExtraInfo = AgentTag;
            return inp;
        }

        private static Win32.INPUT MakeMouseInput(uint flags, int dx, int dy, uint data)
        {
            var inp = new Win32.INPUT();
            inp.type = Win32.INPUT_MOUSE;
            inp.u.mi.dx = dx;
            inp.u.mi.dy = dy;
            inp.u.mi.mouseData = data;
            inp.u.mi.dwFlags = flags;
            inp.u.mi.dwExtraInfo = AgentTag;
            return inp;
        }

        private static Win32.INPUT MakeMoveInput(Win32.POINT pt)
        {
            int left = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN);
            int top = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
            int width = Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN);
            int height = Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN);
            if (width <= 1 || height <= 1)
                throw new NativeFailure("SESSION_LOCKED", "Virtual desktop has no usable bounds.");
            int nx = (int)Math.Round((pt.X - left) * 65535.0 / (width - 1));
            int ny = (int)Math.Round((pt.Y - top) * 65535.0 / (height - 1));
            return MakeMouseInput(Win32.MOUSEEVENTF_MOVE | Win32.MOUSEEVENTF_ABSOLUTE | Win32.MOUSEEVENTF_VIRTUALDESK, nx, ny, 0);
        }

        private static void SendChecked(Win32.INPUT[] inputs)
        {
            uint sent = Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Win32.INPUT)));
            if (sent != (uint)inputs.Length)
                throw new NativeFailure("INPUT_BLOCKED", "Windows did not dispatch all SendInput events (UIPI or lock screen may have blocked input).");
        }

        private static Forms.Keys ResolveModifier(string name)
        {
            string low = (name ?? "").Trim().ToLowerInvariant();
            if (low == "ctrl" || low == "control") return Forms.Keys.ControlKey;
            if (low == "alt" || low == "option") return Forms.Keys.Menu;
            if (low == "shift") return Forms.Keys.ShiftKey;
            if (low == "win" || low == "meta" || low == "super" || low == "command") return Forms.Keys.LWin;
            throw new NativeFailure("INVALID_ARGUMENT", "Unknown modifier: " + name);
        }

        private static void ResolveKey(string name, IntPtr layout, bool allowModifiers, out Forms.Keys vk, out bool extended, out List<Forms.Keys> extraMods)
        {
            extraMods = new List<Forms.Keys>();
            extended = false;
            string low = (name ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(low)) throw new NativeFailure("INVALID_ARGUMENT", "Key name is required.");

            if (allowModifiers && (low == "ctrl" || low == "control" || low == "alt" || low == "shift" || low == "win" || low == "meta"))
            {
                vk = ResolveModifier(low);
                extended = (vk == Forms.Keys.LWin);
                return;
            }
            if (low.Length >= 2 && low[0] == 'f')
            {
                int fn;
                if (int.TryParse(low.Substring(1), out fn) && fn >= 1 && fn <= 24)
                {
                    vk = (Forms.Keys)((int)Forms.Keys.F1 + fn - 1);
                    return;
                }
            }
            switch (low)
            {
                case "enter": case "return": vk = Forms.Keys.Enter; return;
                case "tab": vk = Forms.Keys.Tab; return;
                case "escape": case "esc": vk = Forms.Keys.Escape; return;
                case "backspace": vk = Forms.Keys.Back; return;
                case "delete": case "del": case "forwarddelete": vk = Forms.Keys.Delete; extended = true; return;
                case "insert": vk = Forms.Keys.Insert; extended = true; return;
                case "home": vk = Forms.Keys.Home; extended = true; return;
                case "end": vk = Forms.Keys.End; extended = true; return;
                case "pageup": vk = Forms.Keys.PageUp; extended = true; return;
                case "pagedown": vk = Forms.Keys.PageDown; extended = true; return;
                case "left": case "arrowleft": vk = Forms.Keys.Left; extended = true; return;
                case "up": case "arrowup": vk = Forms.Keys.Up; extended = true; return;
                case "right": case "arrowright": vk = Forms.Keys.Right; extended = true; return;
                case "down": case "arrowdown": vk = Forms.Keys.Down; extended = true; return;
                case "space": vk = Forms.Keys.Space; return;
                case "capslock": vk = Forms.Keys.CapsLock; return;
                case "printscreen": vk = Forms.Keys.PrintScreen; extended = true; return;
            }
            char ch = (low == "plus") ? '+' : (name.Length == 1 ? (char.IsLetter(name[0]) ? char.ToLowerInvariant(name[0]) : name[0]) : '\0');
            if (ch == '\0')
                throw new NativeFailure("UNSUPPORTED", "Unknown key name '" + name + "'; use type_text for literal strings.");
            short mapped = Win32.VkKeyScanEx(ch, layout);
            if (mapped == -1)
                throw new NativeFailure("UNSUPPORTED", "Character has no virtual key in target keyboard layout; use type_text.");
            vk = (Forms.Keys)(mapped & 0xFF);
            if ((mapped & 0x100) != 0) extraMods.Add(Forms.Keys.ShiftKey);
            if ((mapped & 0x200) != 0) extraMods.Add(Forms.Keys.ControlKey);
            if ((mapped & 0x400) != 0) extraMods.Add(Forms.Keys.Menu);
        }

        private static void RequireForegroundAndUnhindered(IntPtr hwnd, Win32.POINT? hitPt)
        {
            DesktopSession.RequireInteractive();
            IntPtr fg = Win32.GetAncestor(Win32.GetForegroundWindow(), 2);
            if (fg != hwnd)
                throw new NativeFailure("FOREGROUND_REQUIRED", "System input requires the target window to be in the foreground. Activate it explicitly first, then re-observe.");
            if (hitPt.HasValue)
            {
                IntPtr under = Win32.GetAncestor(Win32.WindowFromPoint(hitPt.Value), 2);
                if (under != hwnd)
                    throw new NativeFailure("WINDOW_OBSCURED", "Another window covers the target point; bring the target window forward and re-observe.");
            }
        }

        private static Win32.POINT ToScreenPoint(Win32.RECT winRect, double x, double y, bool relative)
        {
            double px = relative ? (x * winRect.Width / 1000.0) : x;
            double py = relative ? (y * winRect.Height / 1000.0) : y;
            if (double.IsNaN(px) || double.IsInfinity(px) || double.IsNaN(py) || double.IsInfinity(py)
                || px < 0 || py < 0 || px >= winRect.Width || py >= winRect.Height)
                throw new NativeFailure("INVALID_ARGUMENT", string.Format("Coordinates ({0}, {1}) are outside window bounds ({2}x{3}).", px, py, winRect.Width, winRect.Height));
            return new Win32.POINT
            {
                X = winRect.Left + Math.Min(winRect.Width - 1, (int)Math.Round(px)),
                Y = winRect.Top + Math.Min(winRect.Height - 1, (int)Math.Round(py))
            };
        }

        private static IntPtr ResolveBackgroundMouseChild(IntPtr hwnd, Win32.POINT screenPt, out Win32.POINT clientPt)
        {
            // Chromium / Electron (Chrome_WidgetWin_*) handles mouse input on the top-level HWNDMessageHandler
            // rather than Intermediate D3D Window or Chrome_RenderWidgetHostHWND.
            if (IsChromiumWindow(hwnd))
            {
                Win32.POINT topPt = screenPt;
                if (!Win32.ScreenToClient(hwnd, ref topPt))
                    throw new NativeFailure("WINDOW_CHANGED", "ScreenToClient failed for target window.");
                clientPt = topPt;
                return hwnd;
            }
            IntPtr recipient = hwnd;
            while (true)
            {
                Win32.POINT pt = screenPt;
                if (!Win32.ScreenToClient(recipient, ref pt))
                    throw new NativeFailure("WINDOW_CHANGED", "ScreenToClient failed for target window.");
                IntPtr child = Win32.ChildWindowFromPointEx(recipient, pt,
                    Win32.CWP_SKIPINVISIBLE | Win32.CWP_SKIPDISABLED | Win32.CWP_SKIPTRANSPARENT);
                if (child == IntPtr.Zero || child == recipient)
                {
                    clientPt = pt;
                    return recipient;
                }
                recipient = child;
            }
        }

        private static IntPtr MakeLParam(int x, int y)
        {
            return new IntPtr((y << 16) | (x & 0xFFFF));
        }

        public Dictionary<string, object> Click(IntPtr hwnd, double x, double y, bool relative, string button, int clickCount, string[] modifiers, int holdMs, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);

            Win32.RECT winRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                throw new NativeFailure("WINDOW_CHANGED", "Window bounds unavailable.");

            Win32.POINT pt = ToScreenPoint(winRect, x, y, relative);
            IntPtr fgBefore = Win32.GetForegroundWindow();

            if (!useSystemInput)
            {
                uint mask, msgDown, msgUp, msgDbl;
                if (button == "right") { mask = Win32.MK_RBUTTON; msgDown = Win32.WM_RBUTTONDOWN; msgUp = Win32.WM_RBUTTONUP; msgDbl = Win32.WM_RBUTTONDBLCLK; }
                else if (button == "middle") { mask = Win32.MK_MBUTTON; msgDown = Win32.WM_MBUTTONDOWN; msgUp = Win32.WM_MBUTTONUP; msgDbl = Win32.WM_MBUTTONDBLCLK; }
                else { mask = Win32.MK_LBUTTON; msgDown = Win32.WM_LBUTTONDOWN; msgUp = Win32.WM_LBUTTONUP; msgDbl = Win32.WM_LBUTTONDBLCLK; }

                Win32.POINT clientPt;
                IntPtr recipient = ResolveBackgroundMouseChild(hwnd, pt, out clientPt);
                IntPtr lParam = MakeLParam(clientPt.X, clientPt.Y);
                bool supportsDbl = ((Win32.GetClassLongPtr(recipient, Win32.GCL_STYLE).ToUInt64() & Win32.CS_DBLCLKS) != 0);

                uint modFlags = 0;
                if (modifiers != null)
                {
                    for (int i = 0; i < modifiers.Length; i++)
                    {
                        var mk = ResolveModifier(modifiers[i]);
                        if (mk == Forms.Keys.ControlKey) modFlags |= Win32.MK_CONTROL;
                        if (mk == Forms.Keys.ShiftKey) modFlags |= Win32.MK_SHIFT;
                    }
                }

                Win32.PostMessage(recipient, Win32.WM_MOUSEMOVE, new UIntPtr(modFlags), lParam);
                for (int c = 0; c < clickCount; c++)
                {
                    uint downMsg = (supportsDbl && c % 2 == 1) ? msgDbl : msgDown;
                    Win32.PostMessage(recipient, downMsg, new UIntPtr(mask | modFlags), lParam);
                    if (holdMs > 0) Thread.Sleep(holdMs);
                    Win32.PostMessage(recipient, msgUp, new UIntPtr(modFlags), lParam);
                    if (c + 1 < clickCount) Thread.Sleep(40);
                }

                IntPtr fgAfter = Win32.GetForegroundWindow();
                return new Dictionary<string, object>
                {
                    { "dispatched", true },
                    { "route", "window-message" },
                    { "foregroundChanged", fgBefore != fgAfter }
                };
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, pt);

            uint downFlag, upFlag;
            if (button == "right") { downFlag = Win32.MOUSEEVENTF_RIGHTDOWN; upFlag = Win32.MOUSEEVENTF_RIGHTUP; }
            else if (button == "middle") { downFlag = Win32.MOUSEEVENTF_MIDDLEDOWN; upFlag = Win32.MOUSEEVENTF_MIDDLEUP; }
            else { downFlag = Win32.MOUSEEVENTF_LEFTDOWN; upFlag = Win32.MOUSEEVENTF_LEFTUP; }

            var modKeys = new List<Forms.Keys>();
            if (modifiers != null)
            {
                for (int i = 0; i < modifiers.Length; i++)
                {
                    var mk = ResolveModifier(modifiers[i]);
                    if (!modKeys.Contains(mk)) modKeys.Add(mk);
                }
            }

            var pressedMods = new List<Forms.Keys>();
            try
            {
                for (int i = 0; i < modKeys.Count; i++)
                {
                    uint fl = modKeys[i] == Forms.Keys.LWin ? Win32.KEYEVENTF_EXTENDEDKEY : 0;
                    SendChecked(new Win32.INPUT[] { MakeKeyInput((ushort)modKeys[i], 0, fl) });
                    pressedMods.Add(modKeys[i]);
                }
                SendChecked(new Win32.INPUT[] { MakeMoveInput(pt) });
                for (int c = 0; c < clickCount; c++)
                {
                    SendChecked(new Win32.INPUT[] { MakeMouseInput(downFlag, 0, 0, 0) });
                    if (holdMs > 0) Thread.Sleep(holdMs);
                    SendChecked(new Win32.INPUT[] { MakeMouseInput(upFlag, 0, 0, 0) });
                    if (c + 1 < clickCount) Thread.Sleep(40);
                }
            }
            finally
            {
                for (int i = pressedMods.Count - 1; i >= 0; i--)
                {
                    uint fl = Win32.KEYEVENTF_KEYUP | (pressedMods[i] == Forms.Keys.LWin ? Win32.KEYEVENTF_EXTENDEDKEY : 0);
                    Win32.SendInput(1, new Win32.INPUT[] { MakeKeyInput((ushort)pressedMods[i], 0, fl) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                }
            }

            return new Dictionary<string, object>
            {
                { "dispatched", true },
                { "route", "system-input" },
                { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
            };
        }

        public Dictionary<string, object> MouseMove(IntPtr hwnd, double x, double y, bool relative, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            Win32.RECT winRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                throw new NativeFailure("WINDOW_CHANGED", "Window bounds unavailable.");
            Win32.POINT pt = ToScreenPoint(winRect, x, y, relative);
            IntPtr fgBefore = Win32.GetForegroundWindow();

            if (!useSystemInput)
            {
                Win32.POINT clientPt;
                IntPtr recipient = ResolveBackgroundMouseChild(hwnd, pt, out clientPt);
                Win32.PostMessage(recipient, Win32.WM_MOUSEMOVE, UIntPtr.Zero, MakeLParam(clientPt.X, clientPt.Y));
                return new Dictionary<string, object> { { "dispatched", true }, { "hoverRoute", "window-message" }, { "systemPointerMoved", false }, { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() } };
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, pt);
            SendChecked(new Win32.INPUT[] { MakeMoveInput(pt) });
            return new Dictionary<string, object> { { "dispatched", true }, { "hoverRoute", "system-pointer" }, { "systemPointerMoved", true }, { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() } };
        }

        public Dictionary<string, object> Drag(IntPtr hwnd, double fromX, double fromY, double toX, double toY, bool relative, string button, int durationMs, int steps, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            Win32.RECT winRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                throw new NativeFailure("WINDOW_CHANGED", "Window bounds unavailable.");
            Win32.POINT pFrom = ToScreenPoint(winRect, fromX, fromY, relative);
            Win32.POINT pTo = ToScreenPoint(winRect, toX, toY, relative);
            if (steps < 2) steps = 10;
            if (durationMs < 50) durationMs = 200;
            int delay = Math.Max(10, durationMs / steps);

            if (!useSystemInput)
            {
                uint mask = button == "right" ? Win32.MK_RBUTTON : (button == "middle" ? Win32.MK_MBUTTON : Win32.MK_LBUTTON);
                uint downMsg = button == "right" ? Win32.WM_RBUTTONDOWN : (button == "middle" ? Win32.WM_MBUTTONDOWN : Win32.WM_LBUTTONDOWN);
                uint upMsg = button == "right" ? Win32.WM_RBUTTONUP : (button == "middle" ? Win32.WM_MBUTTONUP : Win32.WM_LBUTTONUP);
                Win32.POINT clientFrom;
                IntPtr recipient = ResolveBackgroundMouseChild(hwnd, pFrom, out clientFrom);
                Win32.PostMessage(recipient, Win32.WM_MOUSEMOVE, UIntPtr.Zero, MakeLParam(clientFrom.X, clientFrom.Y));
                Win32.PostMessage(recipient, downMsg, new UIntPtr(mask), MakeLParam(clientFrom.X, clientFrom.Y));
                Win32.POINT lastClient = clientFrom;
                try
                {
                    for (int s = 1; s <= steps; s++)
                    {
                        Win32.POINT cur = new Win32.POINT
                        {
                            X = pFrom.X + (int)Math.Round((pTo.X - pFrom.X) * (double)s / steps),
                            Y = pFrom.Y + (int)Math.Round((pTo.Y - pFrom.Y) * (double)s / steps)
                        };
                        Win32.ScreenToClient(recipient, ref cur);
                        lastClient = cur;
                        Win32.PostMessage(recipient, Win32.WM_MOUSEMOVE, new UIntPtr(mask), MakeLParam(cur.X, cur.Y));
                        Thread.Sleep(delay);
                    }
                }
                finally
                {
                    Win32.PostMessage(recipient, upMsg, UIntPtr.Zero, MakeLParam(lastClient.X, lastClient.Y));
                }
                return new Dictionary<string, object> { { "dispatched", true }, { "route", "window-message" } };
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, pFrom);
            uint downFlag = button == "right" ? Win32.MOUSEEVENTF_RIGHTDOWN : (button == "middle" ? Win32.MOUSEEVENTF_MIDDLEDOWN : Win32.MOUSEEVENTF_LEFTDOWN);
            uint upFlag = button == "right" ? Win32.MOUSEEVENTF_RIGHTUP : (button == "middle" ? Win32.MOUSEEVENTF_MIDDLEUP : Win32.MOUSEEVENTF_LEFTUP);
            bool downSent = false;
            try
            {
                SendChecked(new Win32.INPUT[] { MakeMoveInput(pFrom), MakeMouseInput(downFlag, 0, 0, 0) });
                downSent = true;
                for (int s = 1; s <= steps; s++)
                {
                    Thread.Sleep(delay);
                    Win32.POINT cur = new Win32.POINT
                    {
                        X = pFrom.X + (int)Math.Round((pTo.X - pFrom.X) * (double)s / steps),
                        Y = pFrom.Y + (int)Math.Round((pTo.Y - pFrom.Y) * (double)s / steps)
                    };
                    SendChecked(new Win32.INPUT[] { MakeMoveInput(cur) });
                }
            }
            finally
            {
                if (downSent)
                    Win32.SendInput(1, new Win32.INPUT[] { MakeMouseInput(upFlag, 0, 0, 0) }, Marshal.SizeOf(typeof(Win32.INPUT)));
            }
            return new Dictionary<string, object> { { "dispatched", true }, { "route", "system-input" } };
        }

        public Dictionary<string, object> Scroll(IntPtr hwnd, double x, double y, bool relative, int deltaLinesX, int deltaLinesY, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            Win32.RECT winRect;
            if (!WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                throw new NativeFailure("WINDOW_CHANGED", "Window bounds unavailable.");
            Win32.POINT pt = ToScreenPoint(winRect, x, y, relative);
            IntPtr fgBefore = Win32.GetForegroundWindow();

            int wheelDeltaY = 0;
            if (deltaLinesY != 0)
            {
                uint lines;
                if (!Win32.SystemParametersInfo(0x0068, 0, out lines, 0) || lines == 0 || lines == uint.MaxValue) lines = 3;
                wheelDeltaY = (int)Math.Round(deltaLinesY * 120.0 / Math.Max(1u, lines));
                if (wheelDeltaY == 0) wheelDeltaY = deltaLinesY > 0 ? 120 : -120;
            }
            int wheelDeltaX = 0;
            if (deltaLinesX != 0)
            {
                uint cols;
                if (!Win32.SystemParametersInfo(0x006C, 0, out cols, 0) || cols == 0 || cols == uint.MaxValue) cols = 1;
                wheelDeltaX = (int)Math.Round(-deltaLinesX * 120.0 / Math.Max(1u, cols));
                if (wheelDeltaX == 0) wheelDeltaX = deltaLinesX > 0 ? -120 : 120;
            }

            if (!useSystemInput)
            {
                // Level 4 background scroll via WM_MOUSEWHEEL / WM_MOUSEHWHEEL (lParam uses screen coordinates per Win32 spec).
                Win32.POINT clientPt;
                IntPtr recipient = ResolveBackgroundMouseChild(hwnd, pt, out clientPt);
                IntPtr lParam = MakeLParam(pt.X, pt.Y);
                if (wheelDeltaY != 0)
                {
                    uint wParam = ((uint)(ushort)(short)wheelDeltaY) << 16;
                    Win32.PostMessage(recipient, Win32.WM_MOUSEWHEEL, new UIntPtr(wParam), lParam);
                }
                if (wheelDeltaX != 0)
                {
                    uint wParam = ((uint)(ushort)(short)wheelDeltaX) << 16;
                    Win32.PostMessage(recipient, Win32.WM_MOUSEHWHEEL, new UIntPtr(wParam), lParam);
                }
                return new Dictionary<string, object>
                {
                    { "dispatched", true },
                    { "route", "window-message" },
                    { "deltaLinesX", deltaLinesX },
                    { "deltaLinesY", deltaLinesY },
                    { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                };
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, pt);

            var events = new List<Win32.INPUT>();
            events.Add(MakeMoveInput(pt));
            if (wheelDeltaY != 0)
                events.Add(MakeMouseInput(Win32.MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)wheelDeltaY)));
            if (wheelDeltaX != 0)
                events.Add(MakeMouseInput(Win32.MOUSEEVENTF_HWHEEL, 0, 0, unchecked((uint)wheelDeltaX)));
            SendChecked(events.ToArray());
            return new Dictionary<string, object>
            {
                { "dispatched", true },
                { "route", "system-input" },
                { "deltaLinesX", deltaLinesX },
                { "deltaLinesY", deltaLinesY },
                { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
            };
        }

        private static string GetWindowClassName(IntPtr hwnd)
        {
            try
            {
                var sb = new StringBuilder(128);
                int len = Win32.GetClassName(hwnd, sb, sb.Capacity);
                return len > 0 ? sb.ToString() : "";
            }
            catch { return ""; }
        }

        public static bool IsChromiumWindow(IntPtr hwnd)
        {
            string cls = GetWindowClassName(hwnd);
            return cls.StartsWith("Chrome_WidgetWin_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsWin32EditHost(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            string cls = GetWindowClassName(h);
            return string.Equals(cls, "Edit", StringComparison.OrdinalIgnoreCase)
                || cls.IndexOf(".EDIT.", StringComparison.OrdinalIgnoreCase) >= 0
                || cls.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase);
        }

        public static IntPtr ResolveElementHostHwnd(AutomationElement el)
        {
            if (el == null) return IntPtr.Zero;
            try
            {
                int[] rid = el.GetRuntimeId();
                if (rid != null && rid.Length >= 2 && rid[0] == 42 && rid[1] != 0)
                {
                    IntPtr h = new IntPtr(rid[1]);
                    if (Win32.IsWindow(h)) return h;
                }
            }
            catch { }
            try
            {
                var cur = el;
                for (int i = 0; i < 8 && cur != null; i++)
                {
                    int nh = cur.Current.NativeWindowHandle;
                    if (nh != 0)
                    {
                        IntPtr h = new IntPtr(nh);
                        if (Win32.IsWindow(h)) return h;
                    }
                    cur = TreeWalker.RawViewWalker.GetParent(cur);
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        private static IntPtr ResolveBackgroundKeyRecipient(IntPtr hwnd, uint targetThread, ElementRef elOpt)
        {
            // 0. Chromium / Electron (Chrome_WidgetWin_*) dispatches WM_CHAR / WM_KEYDOWN through the top-level
            // HWNDMessageHandler (hwnd), NOT the accessibility child Chrome_RenderWidgetHostHWND (which drops WM_CHAR).
            if (IsChromiumWindow(hwnd)) return hwnd;

            // 1. If we have a specific native UIA Edit element, prefer its exact host HWND.
            if (elOpt != null && elOpt.Element != null)
            {
                IntPtr elHost = ResolveElementHostHwnd(elOpt.Element);
                if (elHost != IntPtr.Zero && elHost != hwnd && IsWin32EditHost(elHost))
                    return elHost;
            }

            // 2. GetGUIThreadInfo works cross-thread without AttachThreadInput (avoiding input-queue coupling/focus flicker).
            try
            {
                var info = new Win32.GUITHREADINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(Win32.GUITHREADINFO));
                if (Win32.GetGUIThreadInfo(targetThread, ref info) && info.hwndFocus != IntPtr.Zero)
                    return info.hwndFocus;
            }
            catch { }

            // 3. If window is unfocused (hwndFocus == 0), try child at element center first.
            if (elOpt != null && elOpt.HasCenter)
            {
                try
                {
                    Win32.RECT winRect;
                    if (WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                    {
                        Win32.POINT screenPt = ToScreenPoint(winRect, elOpt.CenterX, elOpt.CenterY, false);
                        Win32.POINT unusedClient;
                        IntPtr child = ResolveBackgroundMouseChild(hwnd, screenPt, out unusedClient);
                        if (child != IntPtr.Zero && child != hwnd) return child;
                    }
                }
                catch { }
            }

            // 4. Prefer native Edit / WinForms .EDIT. / RichEdit child window.
            IntPtr preferred = IntPtr.Zero;
            Win32.EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr lParam)
            {
                if (IsWin32EditHost(child))
                {
                    preferred = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return preferred != IntPtr.Zero ? preferred : hwnd;
        }

        public void FocusElementInBackground(IntPtr hwnd, ElementRef el)
        {
            bool isChromium = IsChromiumWindow(hwnd);
            // For non-Chromium native controls, skip if UIA already reports keyboard focus.
            // For background Chromium/Electron, always click the top-level Chrome_WidgetWin_* at element center
            // so Blink focuses the exact DOM textarea/contenteditable without activating or stealing foreground!
            if (!isChromium)
            {
                try
                {
                    if (el != null && el.Element != null && el.Element.Current.HasKeyboardFocus)
                        return;
                }
                catch { }
            }

            try
            {
                Win32.POINT screenPt = new Win32.POINT();
                bool havePt = false;
                // Prefer live UIA BoundingRectangle (handles windows that were just unminimized behind foreground).
                if (el != null && el.Element != null)
                {
                    try
                    {
                        var liveRect = el.Element.Current.BoundingRectangle;
                        if (!liveRect.IsEmpty && liveRect.Width > 1 && liveRect.Height > 1)
                        {
                            screenPt = new Win32.POINT
                            {
                                X = (int)Math.Round(liveRect.Left + liveRect.Width / 2.0),
                                Y = (int)Math.Round(liveRect.Top + liveRect.Height / 2.0)
                            };
                            havePt = true;
                        }
                    }
                    catch { }
                }
                if (!havePt && el != null && el.HasCenter)
                {
                    Win32.RECT winRect;
                    if (WindowDiscovery.TryGetVisibleBounds(hwnd, out winRect))
                    {
                        screenPt = ToScreenPoint(winRect, el.CenterX, el.CenterY, false);
                        havePt = true;
                    }
                }
                if (!havePt) return;

                if (isChromium)
                {
                    Win32.POINT clientPt = screenPt;
                    if (Win32.ScreenToClient(hwnd, ref clientPt))
                    {
                        IntPtr lParam = MakeLParam(clientPt.X, clientPt.Y);
                        Win32.PostMessage(hwnd, Win32.WM_MOUSEMOVE, UIntPtr.Zero, lParam);
                        Win32.PostMessage(hwnd, Win32.WM_LBUTTONDOWN, new UIntPtr(Win32.MK_LBUTTON), lParam);
                        Win32.PostMessage(hwnd, Win32.WM_LBUTTONUP, UIntPtr.Zero, lParam);
                        return;
                    }
                }

                Win32.POINT childClientPt;
                IntPtr recipient = ResolveBackgroundMouseChild(hwnd, screenPt, out childClientPt);
                IntPtr lParam2 = MakeLParam(childClientPt.X, childClientPt.Y);
                Win32.PostMessage(recipient, Win32.WM_MOUSEMOVE, UIntPtr.Zero, lParam2);
                Win32.PostMessage(recipient, Win32.WM_LBUTTONDOWN, new UIntPtr(Win32.MK_LBUTTON), lParam2);
                Win32.PostMessage(recipient, Win32.WM_LBUTTONUP, UIntPtr.Zero, lParam2);
            }
            catch { }
        }

        private static void PostKeyTapNoAttach(IntPtr recipient, Forms.Keys vk, bool extended, IntPtr layout)
        {
            uint scan = Win32.MapVirtualKeyEx((uint)vk, 0, layout) & 0xFFu;
            uint downLp = 1u | (scan << 16) | (extended ? (1u << 24) : 0u);
            uint upLp = downLp | (1u << 30) | (1u << 31);
            Win32.PostMessage(recipient, Win32.WM_KEYDOWN, new UIntPtr((uint)vk), unchecked((IntPtr)(int)downLp));
            Win32.PostMessage(recipient, Win32.WM_KEYUP, new UIntPtr((uint)vk), unchecked((IntPtr)(int)upLp));
        }

        private static string WaitForValueDropOrEmpty(AutomationElement el, int prevLen, int maxWaitMs)
        {
            var sw = Stopwatch.StartNew();
            string lastVal = null;
            int stable = 0;
            while (true)
            {
                string cur;
                if (!UiaEngine.TryReadValue(el, out cur)) return null;
                cur = cur ?? "";
                if (cur.Length == 0) return "";
                if (cur.Length < prevLen)
                {
                    if (string.Equals(cur, lastVal, StringComparison.Ordinal))
                    {
                        stable++;
                        if (stable >= 2) return cur;
                    }
                    else
                    {
                        lastVal = cur;
                        stable = 0;
                    }
                }
                if (sw.ElapsedMilliseconds >= maxWaitMs) return cur;
                Thread.Sleep(20);
            }
        }

        public bool ClearFocusedTextInBackground(IntPtr hwnd, ElementRef el, int estimatedChars)
        {
            return ClearFocusedTextInBackground(hwnd, el, estimatedChars, false);
        }

        public bool ClearFocusedTextInBackground(IntPtr hwnd, ElementRef el, int estimatedChars, bool assumeOccluded)
        {
            if (el == null || el.Element == null || estimatedChars <= 0) return false;
            uint pid;
            uint targetThread = Win32.GetWindowThreadProcessId(hwnd, out pid);
            IntPtr recipient = ResolveBackgroundKeyRecipient(hwnd, targetThread, el);
            IntPtr layout = Win32.GetKeyboardLayout(targetThread);

            // When 100%-occluded on Chromium/Electron, UIA ValuePattern is frozen/lagging; do not early-exit on stale UIA reads.
            // Send a single deterministic batched Back + Delete pass covering the upper-bound estimate in both directions.
            if (assumeOccluded)
            {
                int taps = Math.Min(estimatedChars + 4, 1200);
                for (int i = 0; i < taps; i++)
                {
                    PostKeyTapNoAttach(recipient, Forms.Keys.Back, false, layout);
                    if ((i + 1) % 32 == 0) Thread.Sleep(15);
                }
                Thread.Sleep(15);
                for (int i = 0; i < taps; i++)
                {
                    PostKeyTapNoAttach(recipient, Forms.Keys.Delete, true, layout);
                    if ((i + 1) % 32 == 0) Thread.Sleep(15);
                }
                Thread.Sleep(15);
                return true;
            }

            int remainingLen = estimatedChars;
            bool anyReduced = false;
            for (int pass = 0; pass < 3 && remainingLen > 0; pass++)
            {
                int backTaps = Math.Min(remainingLen + 2, 600);
                for (int i = 0; i < backTaps; i++)
                {
                    PostKeyTapNoAttach(recipient, Forms.Keys.Back, false, layout);
                    if ((i + 1) % 32 == 0) Thread.Sleep(15);
                }
                string afterBack = WaitForValueDropOrEmpty(el.Element, remainingLen, 140);
                if (afterBack == null) return anyReduced;
                if (afterBack.Length < remainingLen) anyReduced = true;
                if (afterBack.Length == 0) return true;

                int delTaps = Math.Min(afterBack.Length + 2, 600);
                for (int i = 0; i < delTaps; i++)
                {
                    PostKeyTapNoAttach(recipient, Forms.Keys.Delete, true, layout);
                    if ((i + 1) % 32 == 0) Thread.Sleep(15);
                }
                string afterDel = WaitForValueDropOrEmpty(el.Element, afterBack.Length, 140);
                if (afterDel == null) return anyReduced;
                if (afterDel.Length < afterBack.Length) anyReduced = true;
                if (afterDel.Length == 0) return true;
                if (afterDel.Length >= remainingLen) break;
                remainingLen = afterDel.Length;
            }
            return anyReduced;
        }

        public Dictionary<string, object> TypeText(IntPtr hwnd, string text, bool useSystemInput, int maxWaitMs)
        {
            return TypeText(hwnd, text, useSystemInput, maxWaitMs, null);
        }

        public Dictionary<string, object> TypeText(IntPtr hwnd, string text, bool useSystemInput, int maxWaitMs, ElementRef elOpt)
        {
            DesktopSession.RequireInteractive();
            if (text == null) text = "";
            uint pid;
            uint targetThread = Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            IntPtr fgBefore = Win32.GetForegroundWindow();

            if (!useSystemInput)
            {
                bool isChromium = IsChromiumWindow(hwnd);
                bool occluded = WindowDiscovery.IsWindowCompletelyOccluded(hwnd);
                IntPtr recipient = ResolveBackgroundKeyRecipient(hwnd, targetThread, elOpt);
                IntPtr layout = Win32.GetKeyboardLayout(targetThread);
                uint enterScan = Win32.MapVirtualKeyEx((uint)Forms.Keys.Enter, 0, layout) & 0xFFu;
                IntPtr enterDownLp = new IntPtr((int)(1u | (enterScan << 16)));
                IntPtr enterUpLp = unchecked((IntPtr)(int)(0xC0000001u | (enterScan << 16)));
                // Batch WM_CHAR posts and yield every 32 chars (instead of sleeping per char, which quantizes to ~15.6ms/char on Windows' 64Hz timer).
                int posted = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '\r') continue;
                    if (c == '\n')
                    {
                        if (!isChromium)
                        {
                            // Direct WM_CHAR(0x0D) stays strictly FIFO in the Win32 posted queue, preventing
                            // TranslateMessage from re-posting 0x0D behind later WM_CHAR messages on UI thread stalls.
                            Win32.PostMessage(recipient, Win32.WM_CHAR, new UIntPtr(0x0Du), enterDownLp);
                            posted++;
                            if (posted % 32 == 0) Thread.Sleep(15);
                        }
                        else
                        {
                            // Chromium/Electron: post WM_KEYDOWN + WM_KEYUP only; Chromium synthesizes a single newline.
                            Win32.PostMessage(recipient, Win32.WM_KEYDOWN, new UIntPtr((uint)Forms.Keys.Enter), enterDownLp);
                            Win32.PostMessage(recipient, Win32.WM_KEYUP, new UIntPtr((uint)Forms.Keys.Enter), enterUpLp);
                            posted++;
                            Thread.Sleep(20);
                        }
                    }
                    else
                    {
                        if (!Win32.PostMessage(recipient, Win32.WM_CHAR, new UIntPtr((uint)c), new IntPtr(1)))
                        {
                            Thread.Sleep(15);
                            if (!Win32.PostMessage(recipient, Win32.WM_CHAR, new UIntPtr((uint)c), new IntPtr(1)))
                                break;
                        }
                        posted++;
                        if (posted % 32 == 0 && !char.IsHighSurrogate(c))
                            Thread.Sleep(15);
                    }
                }
                var res = new Dictionary<string, object>
                {
                    { "dispatched", true },
                    { "route", "window-message" },
                    { "recipientHwnd", recipient.ToInt64().ToString(CultureInfo.InvariantCulture) },
                    { "chars", posted },
                    { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() },
                    { "occluded", occluded }
                };
                if (isChromium)
                {
                    var gui = new Win32.GUITHREADINFO { cbSize = (uint)Marshal.SizeOf(typeof(Win32.GUITHREADINFO)) };
                    bool threadFocusDetected = Win32.GetGUIThreadInfo(targetThread, ref gui) && gui.hwndFocus != IntPtr.Zero;
                    res["isChromium"] = true;
                    res["elementTargeted"] = (elOpt != null);
                    res["threadFocusDetected"] = threadFocusDetected;
                }
                if (occluded || (isChromium && elOpt == null))
                {
                    res["needsVerify"] = true;
                    if (occluded && isChromium && elOpt == null)
                    {
                        res["hint"] = "Target Chromium/Electron window is 100%-occluded and raw type_text does not focus a control first; input may be silently dropped unless a control already holds focus. Prefer desktop_act(action='set_value', elementId=...) or verify via desktop_observe.";
                    }
                    else if (isChromium && elOpt == null)
                    {
                        res["hint"] = "Background Chromium/Electron raw type_text requires an already-focused control; prefer set_value(elementId) or verify via desktop_observe(mode='tree', showDiff=true).";
                    }
                    else
                    {
                        res["hint"] = "Target window is 100%-occluded; verify resulting text via desktop_observe.";
                    }
                }
                return res;
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, null);
            var inputs = new List<Win32.INPUT>();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n')
                {
                    inputs.Add(MakeKeyInput((ushort)Forms.Keys.Enter, 0, 0));
                    inputs.Add(MakeKeyInput((ushort)Forms.Keys.Enter, 0, Win32.KEYEVENTF_KEYUP));
                }
                else if (c == '\t')
                {
                    inputs.Add(MakeKeyInput((ushort)Forms.Keys.Tab, 0, 0));
                    inputs.Add(MakeKeyInput((ushort)Forms.Keys.Tab, 0, Win32.KEYEVENTF_KEYUP));
                }
                else
                {
                    inputs.Add(MakeKeyInput(0, (ushort)c, Win32.KEYEVENTF_UNICODE));
                    inputs.Add(MakeKeyInput(0, (ushort)c, Win32.KEYEVENTF_UNICODE | Win32.KEYEVENTF_KEYUP));
                }
            }
            if (inputs.Count > 0) SendChecked(inputs.ToArray());
            return new Dictionary<string, object> { { "dispatched", true }, { "route", "system-input" }, { "chars", text.Length }, { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() } };
        }

        public Dictionary<string, object> PressKey(IntPtr hwnd, string keyName, string[] modifiers, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            uint targetThread = Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            IntPtr layout = Win32.GetKeyboardLayout(targetThread);
            IntPtr fgBefore = Win32.GetForegroundWindow();

            Forms.Keys vk;
            bool extended;
            List<Forms.Keys> extraMods;
            ResolveKey(keyName, layout, false, out vk, out extended, out extraMods);
            var mods = new List<Forms.Keys>();
            if (modifiers != null)
            {
                for (int i = 0; i < modifiers.Length; i++)
                {
                    var mk = ResolveModifier(modifiers[i]);
                    if (!mods.Contains(mk)) mods.Add(mk);
                }
            }
            for (int i = 0; i < extraMods.Count; i++)
            {
                if (!mods.Contains(extraMods[i])) mods.Add(extraMods[i]);
            }

            if (!useSystemInput)
            {
                uint curThread = Win32.GetCurrentThreadId();
                if (!Win32.AttachThreadInput(curThread, targetThread, true))
                    throw new NativeFailure("UNSUPPORTED", "Cannot attach to target UI thread for background key press (e.g. UWP); use useSystemInput=true with foreground focus.");
                try
                {
                    var info = new Win32.GUITHREADINFO();
                    info.cbSize = (uint)Marshal.SizeOf(typeof(Win32.GUITHREADINFO));
                    IntPtr recipient = (Win32.GetGUIThreadInfo(targetThread, ref info) && info.hwndFocus != IntPtr.Zero) ? info.hwndFocus : hwnd;

                    byte[] state = new byte[256];
                    Win32.GetKeyboardState(state);
                    for (int i = 0; i < mods.Count; i++)
                    {
                        state[(int)mods[i]] |= 0x80;
                        Win32.SetKeyboardState(state);
                        PostSingleVk(recipient, mods[i], mods[i] == Forms.Keys.LWin, true, layout);
                    }
                    state[(int)vk] |= 0x80;
                    Win32.SetKeyboardState(state);
                    PostSingleVk(recipient, vk, extended, true, layout);
                    Thread.Sleep(30);
                    state[(int)vk] &= 0x7F;
                    Win32.SetKeyboardState(state);
                    PostSingleVk(recipient, vk, extended, false, layout);
                    for (int i = mods.Count - 1; i >= 0; i--)
                    {
                        state[(int)mods[i]] &= 0x7F;
                        Win32.SetKeyboardState(state);
                        PostSingleVk(recipient, mods[i], mods[i] == Forms.Keys.LWin, false, layout);
                    }
                }
                finally
                {
                    Win32.AttachThreadInput(curThread, targetThread, false);
                }
                return new Dictionary<string, object> { { "dispatched", true }, { "route", "window-message" }, { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() } };
            }

            long idleMs;
            if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
            RequireForegroundAndUnhindered(hwnd, null);
            var pressed = new List<Forms.Keys>();
            try
            {
                for (int i = 0; i < mods.Count; i++)
                {
                    uint fl = mods[i] == Forms.Keys.LWin ? Win32.KEYEVENTF_EXTENDEDKEY : 0;
                    SendChecked(new Win32.INPUT[] { MakeKeyInput((ushort)mods[i], 0, fl) });
                    pressed.Add(mods[i]);
                }
                uint kfl = extended ? Win32.KEYEVENTF_EXTENDEDKEY : 0;
                SendChecked(new Win32.INPUT[] { MakeKeyInput((ushort)vk, 0, kfl), MakeKeyInput((ushort)vk, 0, kfl | Win32.KEYEVENTF_KEYUP) });
            }
            finally
            {
                for (int i = pressed.Count - 1; i >= 0; i--)
                {
                    uint fl = Win32.KEYEVENTF_KEYUP | (pressed[i] == Forms.Keys.LWin ? Win32.KEYEVENTF_EXTENDEDKEY : 0);
                    Win32.SendInput(1, new Win32.INPUT[] { MakeKeyInput((ushort)pressed[i], 0, fl) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                }
            }
            return new Dictionary<string, object> { { "dispatched", true }, { "route", "system-input" }, { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() } };
        }

        private static void PostSingleVk(IntPtr recipient, Forms.Keys vk, bool extended, bool down, IntPtr layout)
        {
            uint scan = Win32.MapVirtualKeyEx((uint)vk, 0, layout);
            uint lParam = 1u | ((scan & 0xFFu) << 16);
            if (extended) lParam |= (1u << 24);
            if (!down) lParam |= (1u << 30) | (1u << 31);
            Win32.PostMessage(recipient, down ? Win32.WM_KEYDOWN : Win32.WM_KEYUP, new UIntPtr((uint)vk), unchecked((IntPtr)(int)lParam));
            Thread.Sleep(25);
        }

        public Dictionary<string, object> Paste(IntPtr hwnd, string text, bool restoreClipboard, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            string previous = null;
            bool hadText = false;
            try
            {
                if (restoreClipboard && Forms.Clipboard.ContainsText())
                {
                    previous = Forms.Clipboard.GetText();
                    hadText = true;
                }
            }
            catch { }

            Forms.Clipboard.SetText(text ?? "", Forms.TextDataFormat.UnicodeText);
            Thread.Sleep(30);
            try
            {
                var res = PressKey(hwnd, "v", new string[] { "ctrl" }, useSystemInput, maxWaitMs);
                Thread.Sleep(80);
                return res;
            }
            finally
            {
                if (restoreClipboard && hadText && previous != null)
                {
                    try { Forms.Clipboard.SetText(previous, Forms.TextDataFormat.UnicodeText); }
                    catch { }
                }
            }
        }

        public Dictionary<string, object> SendKeyEvent(IntPtr hwnd, string keyName, string direction, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            bool down = string.Equals(direction, "down", StringComparison.OrdinalIgnoreCase);
            uint pid;
            uint targetThread = Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);
            IntPtr layout = Win32.GetKeyboardLayout(targetThread);

            Forms.Keys vk;
            bool extended;
            List<Forms.Keys> extra;
            ResolveKey(keyName, layout, true, out vk, out extended, out extra);

            if (!useSystemInput)
                throw new NativeFailure("UNSUPPORTED", "send_key_event requires useSystemInput=true on Windows.");

            if (down)
            {
                long idleMs;
                if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                    return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
                RequireForegroundAndUnhindered(hwnd, null);
                uint fl = extended ? Win32.KEYEVENTF_EXTENDEDKEY : 0;
                SendChecked(new Win32.INPUT[] { MakeKeyInput((ushort)vk, 0, fl) });
                _held.Add(new HeldInputEntry
                {
                    Kind = "key",
                    Name = keyName.ToLowerInvariant(),
                    SystemInput = true,
                    WindowHandle = hwnd,
                    Release = delegate
                    {
                        Win32.SendInput(1, new Win32.INPUT[] { MakeKeyInput((ushort)vk, 0, fl | Win32.KEYEVENTF_KEYUP) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                    }
                });
            }
            else
            {
                uint fl = Win32.KEYEVENTF_KEYUP | (extended ? Win32.KEYEVENTF_EXTENDEDKEY : 0);
                Win32.SendInput(1, new Win32.INPUT[] { MakeKeyInput((ushort)vk, 0, fl) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                _held.RemoveAll(delegate(HeldInputEntry e) { return e.Kind == "key" && e.Name == keyName.ToLowerInvariant(); });
            }
            return new Dictionary<string, object> { { "dispatched", true }, { "heldCount", _held.Count } };
        }

        public Dictionary<string, object> ToggleMouse(IntPtr hwnd, string button, string direction, bool useSystemInput, int maxWaitMs)
        {
            DesktopSession.RequireInteractive();
            bool down = string.Equals(direction, "down", StringComparison.OrdinalIgnoreCase);
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            DesktopSession.RequireControllable(pid);

            if (!useSystemInput)
                throw new NativeFailure("UNSUPPORTED", "toggle_mouse requires useSystemInput=true on Windows.");

            uint downFlag = button == "right" ? Win32.MOUSEEVENTF_RIGHTDOWN : (button == "middle" ? Win32.MOUSEEVENTF_MIDDLEDOWN : Win32.MOUSEEVENTF_LEFTDOWN);
            uint upFlag = button == "right" ? Win32.MOUSEEVENTF_RIGHTUP : (button == "middle" ? Win32.MOUSEEVENTF_MIDDLEUP : Win32.MOUSEEVENTF_LEFTUP);

            if (down)
            {
                long idleMs;
                if (!DesktopSession.WaitForInputGap(400, maxWaitMs, false, out idleMs))
                    return DesktopSession.MakeUserActiveResult(false, idleMs, maxWaitMs);
                Win32.POINT cur;
                Win32.GetCursorPos(out cur);
                RequireForegroundAndUnhindered(hwnd, cur);
                SendChecked(new Win32.INPUT[] { MakeMouseInput(downFlag, 0, 0, 0) });
                _held.Add(new HeldInputEntry
                {
                    Kind = "mouse",
                    Name = button.ToLowerInvariant(),
                    SystemInput = true,
                    WindowHandle = hwnd,
                    Release = delegate
                    {
                        Win32.SendInput(1, new Win32.INPUT[] { MakeMouseInput(upFlag, 0, 0, 0) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                    }
                });
            }
            else
            {
                Win32.SendInput(1, new Win32.INPUT[] { MakeMouseInput(upFlag, 0, 0, 0) }, Marshal.SizeOf(typeof(Win32.INPUT)));
                _held.RemoveAll(delegate(HeldInputEntry e) { return e.Kind == "mouse" && e.Name == button.ToLowerInvariant(); });
            }
            return new Dictionary<string, object> { { "dispatched", true }, { "heldCount", _held.Count } };
        }

        public List<Dictionary<string, object>> GetHeld()
        {
            var list = new List<Dictionary<string, object>>();
            for (int i = 0; i < _held.Count; i++)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "kind", _held[i].Kind },
                    { "name", _held[i].Name },
                    { "windowId", _held[i].WindowHandle.ToInt64().ToString(CultureInfo.InvariantCulture) }
                });
            }
            return list;
        }

        public int ReleaseAllHeld()
        {
            int count = _held.Count;
            for (int i = _held.Count - 1; i >= 0; i--)
            {
                try { _held[i].Release(); }
                catch { }
            }
            _held.Clear();
            return count;
        }
    }

    internal sealed class OccludedWriteEntry
    {
        public string Value;
        public string BeforeValue;
        public int MaxDispatchedLen;
        public long TimestampTicks;
    }

    internal static class Program
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };
        private static readonly Dictionary<IntPtr, SnapshotState> Snapshots = new Dictionary<IntPtr, SnapshotState>();
        private static readonly Dictionary<IntPtr, SnapshotState> FullSnapshots = new Dictionary<IntPtr, SnapshotState>();
        private static readonly Dictionary<string, OccludedWriteEntry> PendingOccludedWrites = new Dictionary<string, OccludedWriteEntry>();
        private static readonly Dictionary<long, int> OccludedExtraTypedChars = new Dictionary<long, int>();
        private static readonly InputEngine Inputs = new InputEngine();
        private static readonly StaWorker Sta = new StaWorker("AgyCuaSta");

        private static string Str(IDictionary<string, object> p, string key, string defVal)
        {
            object v;
            if (p != null && p.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return defVal;
        }

        private static int IntVal(IDictionary<string, object> p, string key, int defVal)
        {
            object v;
            if (p != null && p.TryGetValue(key, out v) && v != null) return Convert.ToInt32(v, CultureInfo.InvariantCulture);
            return defVal;
        }

        private static double DoubleVal(IDictionary<string, object> p, string key, double defVal)
        {
            object v;
            if (p != null && p.TryGetValue(key, out v) && v != null) return Convert.ToDouble(v, CultureInfo.InvariantCulture);
            return defVal;
        }

        private static bool BoolVal(IDictionary<string, object> p, string key, bool defVal)
        {
            object v;
            if (p != null && p.TryGetValue(key, out v) && v != null) return Convert.ToBoolean(v, CultureInfo.InvariantCulture);
            return defVal;
        }

        private static string[] StrArray(IDictionary<string, object> p, string key)
        {
            object v;
            if (p == null || !p.TryGetValue(key, out v) || v == null) return null;
            var arr = v as ArrayList;
            if (arr != null)
            {
                var res = new string[arr.Count];
                for (int i = 0; i < arr.Count; i++) res[i] = Convert.ToString(arr[i], CultureInfo.InvariantCulture);
                return res;
            }
            var objArr = v as object[];
            if (objArr != null)
            {
                var res = new string[objArr.Length];
                for (int i = 0; i < objArr.Length; i++) res[i] = Convert.ToString(objArr[i], CultureInfo.InvariantCulture);
                return res;
            }
            return null;
        }

        private static ElementRef ResolveElement(IntPtr hwnd, string snapshotId, string elementId)
        {
            SnapshotState snap;
            if (!Snapshots.TryGetValue(hwnd, out snap) || snap == null || (!string.IsNullOrEmpty(snapshotId) && snap.SnapshotId != snapshotId))
                throw new NativeFailure("STALE_SNAPSHOT", "Read a fresh accessibility tree for this window before using elementId.");
            ElementRef el;
            if (!snap.Elements.TryGetValue(elementId, out el))
                throw new NativeFailure("INVALID_ELEMENT", "Element '" + elementId + "' not found in current snapshot.");
            return el;
        }

        private static object Dispatch(string method, IDictionary<string, object> p)
        {
            switch (method)
            {
                case "ping":
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "pid", Process.GetCurrentProcess().Id },
                        { "inputStructSize", Marshal.SizeOf(typeof(Win32.INPUT)) },
                        { "rawPacketSize", Marshal.SizeOf(typeof(Win32.RAWINPUTPACKET)) },
                        { "pointerSize", IntPtr.Size },
                        { "idle", DesktopSession.GetIdleStatus() }
                    };

                case "getIdleStatus":
                    return DesktopSession.GetIdleStatus();

                case "clearEmergencyStop":
                    return DesktopActivityMonitor.Instance.ClearEmergencyStop();

                case "triggerTestEmergencyStop":
                    if (Environment.GetEnvironmentVariable("AGY_CUA_TEST_MODE") != "1")
                        throw new NativeFailure("UNSUPPORTED", "triggerTestEmergencyStop is only available when AGY_CUA_TEST_MODE=1.");
                    return DesktopActivityMonitor.Instance.TriggerEmergencyStop(Str(p, "trigger", "double_esc"));

                case "setTestIdleOverride":
                    return DesktopActivityMonitor.Instance.SetTestOverride(
                        BoolVal(p, "clear", false),
                        IntVal(p, "allIdleMs", 10000),
                        IntVal(p, "keyboardIdleMs", 10000),
                        IntVal(p, "mouseIdleMs", 10000),
                        Str(p, "cursorWindowId", null));

                case "getCapabilities":
                {
                    bool? locked = DesktopSession.IsLocked();
                    var screens = new List<Dictionary<string, object>>();
                    var allScreens = Forms.Screen.AllScreens;
                    for (int i = 0; i < allScreens.Length; i++)
                    {
                        var sc = allScreens[i];
                        screens.Add(new Dictionary<string, object>
                        {
                            { "device", sc.DeviceName },
                            { "primary", sc.Primary },
                            { "x", sc.Bounds.X }, { "y", sc.Bounds.Y },
                            { "width", sc.Bounds.Width }, { "height", sc.Bounds.Height }
                        });
                    }
                    return new Dictionary<string, object>
                    {
                        { "platform", "windows" },
                        { "sessionLocked", locked },
                        { "elevated", DesktopSession.IsElevated() },
                        { "permissions", new Dictionary<string, object> { { "accessibility", locked != true }, { "screenRecording", locked != true } } },
                        { "screens", screens },
                        { "heldInputs", Inputs.GetHeld() },
                        { "inputMonitor", DesktopSession.GetIdleStatus() }
                    };
                }

                case "listApps":
                {
                    DesktopSession.RequireInteractive();
                    var windows = WindowDiscovery.EnumerateWindows();
                    var grouped = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < windows.Count; i++)
                    {
                        var w = windows[i];
                        Dictionary<string, object> app;
                        if (!grouped.TryGetValue(w.AppId, out app))
                        {
                            app = new Dictionary<string, object>
                            {
                                { "id", w.AppId },
                                { "name", w.ProcessName },
                                { "executablePath", w.ExecutablePath },
                                { "isRunning", true },
                                { "isElevated", w.IsElevated },
                                { "windows", new List<Dictionary<string, object>>() }
                            };
                            grouped[w.AppId] = app;
                        }
                        ((List<Dictionary<string, object>>)app["windows"]).Add(w.ToMap());
                    }
                    return new List<Dictionary<string, object>>(grouped.Values);
                }

                case "listWindows":
                {
                    DesktopSession.RequireInteractive();
                    string filter = Str(p, "filter", "");
                    var windows = WindowDiscovery.EnumerateWindows();
                    var res = new List<Dictionary<string, object>>();
                    for (int i = 0; i < windows.Count; i++)
                    {
                        var w = windows[i];
                        if (!string.IsNullOrEmpty(filter))
                        {
                            bool match = w.WindowId == filter
                                || w.ProcessName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                                || w.Title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                                || w.AppId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                                || w.ExecutablePath.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                            if (!match) continue;
                        }
                        res.Add(w.ToMap());
                    }
                    return res;
                }

                case "describeWindow":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    IntPtr fg = Win32.GetAncestor(Win32.GetForegroundWindow(), 2);
                    var info = WindowDiscovery.DescribeWindow(hwnd, fg);
                    if (info == null) throw new NativeFailure("WINDOW_CHANGED", "Window is no longer accessible.");
                    return info.ToMap();
                }

                case "launchApp":
                {
                    DesktopSession.RequireInteractive();
                    string target = Str(p, "target", "");
                    string args = Str(p, "args", "");
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    if (string.IsNullOrEmpty(target)) throw new NativeFailure("INVALID_ARGUMENT", "target is required.");
                    // Only wait on keyboard activity so free mouse movement never blocks launching an app.
                    long idleMs;
                    if (!DesktopSession.WaitForInputGap(500, maxWaitMs, true, out idleMs))
                        return DesktopSession.MakeUserActiveResult(true, idleMs, maxWaitMs);
                    var psi = new ProcessStartInfo();
                    psi.FileName = target;
                    psi.Arguments = args;
                    psi.UseShellExecute = true;
                    var proc = Process.Start(psi);
                    int pid = 0;
                    try { if (proc != null) pid = proc.Id; } catch { }
                    Thread.Sleep(800);
                    return new Dictionary<string, object> { { "dispatched", true }, { "target", target }, { "pid", pid } };
                }

                case "windowShow":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    bool onlyIfMinimized = BoolVal(p, "onlyIfMinimized", false);
                    bool wasMinimized = Win32.IsIconic(hwnd);
                    if (onlyIfMinimized && !wasMinimized)
                    {
                        return new Dictionary<string, object>
                        {
                            { "dispatched", true },
                            { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) },
                            { "wasMinimized", false },
                            { "keptInBackground", false },
                            { "foregroundChanged", false }
                        };
                    }
                    IntPtr fgBefore = Win32.GetForegroundWindow();
                    IntPtr fgRoot = fgBefore != IntPtr.Zero ? Win32.GetAncestor(fgBefore, 2) : IntPtr.Zero;
                    bool keepBehind = (fgRoot != IntPtr.Zero && fgRoot != hwnd && Win32.IsWindow(fgRoot));
                    bool ok = Win32.ShowWindowAsync(hwnd, Win32.SW_SHOWNOACTIVATE);
                    if (keepBehind)
                    {
                        // Keep the restored window at the bottom of Z-order (HWND_BOTTOM) so it NEVER covers the user's screen.
                        // Count actual unminimized pin hits rather than total loop iterations so slow-restoring Electron windows get full pinning.
                        int unminimizedHits = 0;
                        for (int attempt = 0; attempt < 20; attempt++)
                        {
                            if (!Win32.IsIconic(hwnd))
                            {
                                Win32.SetWindowPos(hwnd, Win32.HWND_BOTTOM, 0, 0, 0, 0,
                                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOSENDCHANGING);
                                unminimizedHits++;
                                if (unminimizedHits >= 4) break;
                            }
                            Thread.Sleep(15);
                        }
                        Win32.SetWindowPos(hwnd, Win32.HWND_BOTTOM, 0, 0, 0, 0,
                            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOSENDCHANGING);
                    }
                    else
                    {
                        Thread.Sleep(100);
                    }
                    return new Dictionary<string, object>
                    {
                        { "dispatched", ok },
                        { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) },
                        { "wasMinimized", wasMinimized },
                        { "keptInBackground", keepBehind },
                        { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                    };
                }

                case "windowActivate":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    // Only check keyboard idle so moving the mouse does not block window activation.
                    long idleMs;
                    if (!DesktopSession.WaitForInputGap(600, maxWaitMs, true, out idleMs))
                        return DesktopSession.MakeUserActiveResult(true, idleMs, maxWaitMs);
                    IntPtr fgBefore = Win32.GetForegroundWindow();
                    if (Win32.IsIconic(hwnd))
                    {
                        Win32.ShowWindowAsync(hwnd, Win32.SW_RESTORE);
                        Thread.Sleep(150);
                    }
                    bool ok = Win32.SetForegroundWindow(hwnd);
                    if (!ok)
                    {
                        uint fgThread = Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out pid);
                        uint curThread = Win32.GetCurrentThreadId();
                        if (fgThread != 0 && Win32.AttachThreadInput(curThread, fgThread, true))
                        {
                            try { ok = Win32.SetForegroundWindow(hwnd); }
                            finally { Win32.AttachThreadInput(curThread, fgThread, false); }
                        }
                    }
                    Thread.Sleep(100);
                    return new Dictionary<string, object>
                    {
                        { "dispatched", ok },
                        { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) },
                        { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                    };
                }

                case "windowMinimize":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    bool ok = Win32.ShowWindowAsync(hwnd, Win32.SW_MINIMIZE);
                    return new Dictionary<string, object> { { "dispatched", ok }, { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) } };
                }

                case "getAccessibilityTree":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxElements = Math.Max(1, Math.Min(10000, IntVal(p, "maxElements", 1500)));
                    int maxDepth = Math.Max(1, Math.Min(100, IntVal(p, "maxDepth", 20)));
                    bool includeMenus = BoolVal(p, "includeMenus", false);
                    bool details = BoolVal(p, "details", false);
                    bool showDiff = BoolVal(p, "showDiff", false);
                    int offset = Math.Max(0, IntVal(p, "offset", 0));
                    string rootElementId = Str(p, "rootElementId", "");
                    string filter = Str(p, "filter", "");
                    bool hasFilter = !string.IsNullOrEmpty(filter.Trim());

                    SnapshotState previous;
                    FullSnapshots.TryGetValue(hwnd, out previous);

                    AutomationElement rootOverride = null;
                    if (!string.IsNullOrEmpty(rootElementId))
                    {
                        var elRef = ResolveElement(hwnd, "", rootElementId);
                        rootOverride = elRef.Element;
                    }

                    bool truncated, hasUnreadable;
                    var snap = UiaEngine.CaptureTree(hwnd, maxElements, maxDepth, includeMenus, details, offset, rootOverride, filter, out truncated, out hasUnreadable);
                    Snapshots[hwnd] = snap;
                    if (!hasFilter && offset == 0 && string.IsNullOrEmpty(rootElementId))
                    {
                        FullSnapshots[hwnd] = snap;
                    }

                    string treeText;
                    if (showDiff && previous != null && !truncated && !hasUnreadable && !hasFilter && offset == 0 && string.IsNullOrEmpty(rootElementId))
                    {
                        var prevLines = (previous.Details == details) ? previous.Lines : (previous.CanonicalLines ?? previous.Lines);
                        var currLines = (previous.Details == details) ? snap.Lines : (snap.CanonicalLines ?? snap.Lines);
                        treeText = UiaEngine.FormatDiff(prevLines, currLines);
                    }
                    else
                    {
                        treeText = string.Join("\n", snap.Lines.ToArray());
                    }

                    IntPtr fg = Win32.GetAncestor(Win32.GetForegroundWindow(), 2);
                    var winInfo = WindowDiscovery.DescribeWindow(hwnd, fg);
                    return new Dictionary<string, object>
                    {
                        { "windowId", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture) },
                        { "snapshotId", snap.SnapshotId },
                        { "elementCount", snap.Elements.Count },
                        { "matchedCount", snap.MatchedCount },
                        { "filter", snap.Filter },
                        { "visitedCount", snap.VisitedCount },
                        { "totalElements", snap.TotalElements },
                        { "totalElementsExact", snap.TotalElementsExact },
                        { "offset", snap.Offset },
                        { "nextOffset", snap.NextOffset },
                        { "resumeFromElementId", snap.ResumeFromElementId },
                        { "truncated", truncated },
                        { "hasUnreadableElements", hasUnreadable },
                        { "window", winInfo != null ? winInfo.ToMap() : null },
                        { "tree", treeText }
                    };
                }

                case "listActions":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), Str(p, "elementId", ""));
                    return new Dictionary<string, object> { { "actions", UiaEngine.ListActions(el.Element) } };
                }

                case "getElementCenter":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), Str(p, "elementId", ""));
                    return new Dictionary<string, object>
                    {
                        { "hasCenter", el.HasCenter },
                        { "x", el.CenterX },
                        { "y", el.CenterY },
                        { "name", el.Name ?? "" },
                        { "controlType", el.ControlType ?? "" }
                    };
                }

                case "invoke":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), Str(p, "elementId", ""));
                    bool dispatched = UiaEngine.InvokeDefault(el.Element);
                    return new Dictionary<string, object> { { "dispatched", dispatched }, { "route", "accessibility" } };
                }

                case "setValue":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    IntPtr fgBefore = Win32.GetForegroundWindow();
                    IntPtr fgRoot = fgBefore != IntPtr.Zero ? Win32.GetAncestor(fgBefore, 2) : IntPtr.Zero;
                    var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), Str(p, "elementId", ""));
                    object val;
                    p.TryGetValue("value", out val);
                    bool verifyFallback = BoolVal(p, "verifyFallback", true);
                    bool isNumeric = val is double || val is float || val is int || val is long || val is decimal;
                    string targetStr = val == null ? "" : Convert.ToString(val, CultureInfo.InvariantCulture);

                    // For background Win32 / WinForms Edit controls, WM_SETTEXT sets value synchronously with ZERO focus steal
                    // (UIA ValuePattern.SetValue internally calls SetFocus on Win32 Edit and steals foreground!).
                    if (fgRoot != hwnd && !isNumeric)
                    {
                        IntPtr editHost = InputEngine.ResolveElementHostHwnd(el.Element);
                        if (InputEngine.IsWin32EditHost(editHost))
                        {
                            UIntPtr smRes;
                            if (Win32.SendMessageTimeout(editHost, Win32.WM_SETTEXT, UIntPtr.Zero, targetStr, Win32.SMTO_ABORTIFHUNG, 2000, out smRes) != IntPtr.Zero)
                            {
                                Thread.Sleep(25);
                                string obsEdit;
                                bool readEdit = UiaEngine.TryReadValue(el.Element, out obsEdit);
                                if (!verifyFallback || !readEdit || string.Equals(obsEdit, targetStr, StringComparison.Ordinal))
                                {
                                    return new Dictionary<string, object>
                                    {
                                        { "dispatched", true },
                                        { "route", "window-message-settext" },
                                        { "verified", readEdit },
                                        { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                                    };
                                }
                            }
                        }
                    }

                    bool isBackgroundChromium = (fgRoot != hwnd) && InputEngine.IsChromiumWindow(hwnd) && !isNumeric && verifyFallback;
                    bool valuePatternUsed = false;
                    if (!isBackgroundChromium)
                    {
                        try
                        {
                            UiaEngine.SetValue(el.Element, val);
                            valuePatternUsed = true;
                        }
                        catch (NativeFailure nf)
                        {
                            if (!verifyFallback || isNumeric || string.IsNullOrEmpty(targetStr) || nf.Code != "UNSUPPORTED")
                                throw;
                        }
                    }

                    if (!verifyFallback || isNumeric)
                    {
                        return new Dictionary<string, object>
                        {
                            { "dispatched", true },
                            { "route", "accessibility" },
                            { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                        };
                    }

                    string observed = null;
                    bool canRead = false;
                    if (valuePatternUsed)
                    {
                        Thread.Sleep(40);
                        canRead = UiaEngine.TryReadValue(el.Element, out observed);
                        if (!canRead || string.Equals(observed, targetStr, StringComparison.Ordinal))
                        {
                            return new Dictionary<string, object>
                            {
                                { "dispatched", true },
                                { "route", "accessibility" },
                                { "verified", canRead },
                                { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() }
                            };
                        }
                    }

                    // Value did not stick (e.g. React/Electron controlled textarea) or background Chromium (where ValuePattern.SetValue steals focus):
                    // NEVER call el.Element.SetFocus() on a background window (it calls SetForegroundWindow and hijacks the screen!).
                    if (isBackgroundChromium || !string.IsNullOrEmpty(targetStr))
                    {
                        long hwndKey = hwnd.ToInt64();
                        string elementIdStr = Str(p, "elementId", "");
                        string occKey = hwndKey.ToString(CultureInfo.InvariantCulture) + "|" + elementIdStr;
                        string expectedNorm = (targetStr ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
                        string beforeVal;
                        bool readBefore = UiaEngine.TryReadValue(el.Element, out beforeVal);
                        string beforeNorm = readBefore ? (beforeVal ?? "").Replace("\r\n", "\n").Replace("\r", "\n") : "";
                        bool beforeIsEffectivelyEmpty = string.IsNullOrEmpty(beforeNorm) || string.Equals(beforeNorm, "\n", StringComparison.Ordinal);

                        bool isOccludedBefore = isBackgroundChromium && WindowDiscovery.IsWindowCompletelyOccluded(hwnd);
                        int extraTyped = 0;
                        OccludedExtraTypedChars.TryGetValue(hwndKey, out extraTyped);

                        OccludedWriteEntry prevOcc = null;
                        int prevUpperLen = 0;
                        if (isBackgroundChromium && PendingOccludedWrites.TryGetValue(occKey, out prevOcc) && prevOcc != null)
                        {
                            double ageSec = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - prevOcc.TimestampTicks).TotalSeconds;
                            if (ageSec <= 60.0)
                            {
                                prevUpperLen = Math.Max(prevOcc.Value != null ? prevOcc.Value.Length : 0, prevOcc.MaxDispatchedLen);
                            }
                            else
                            {
                                PendingOccludedWrites.Remove(occKey);
                                prevOcc = null;
                            }
                        }

                        if (readBefore && !(isOccludedBefore && (prevUpperLen > 0 || extraTyped > 0)))
                        {
                            bool alreadyMatches = string.Equals(beforeNorm, expectedNorm, StringComparison.Ordinal)
                                || (expectedNorm.Length == 0 && beforeIsEffectivelyEmpty)
                                || (expectedNorm.Length > 0 && string.Equals(beforeNorm.TrimEnd('\n'), expectedNorm.TrimEnd('\n'), StringComparison.Ordinal));
                            if (alreadyMatches)
                            {
                                PendingOccludedWrites.Remove(occKey);
                                OccludedExtraTypedChars.Remove(hwndKey);
                                return new Dictionary<string, object>
                                {
                                    { "dispatched", true },
                                    { "route", isBackgroundChromium ? "background-chromium-wm-char" : "accessibility+wm-char-fallback" },
                                    { "fallbackUsed", true },
                                    { "verified", true },
                                    { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() },
                                    { "observedValue", beforeVal ?? "" }
                                };
                            }
                        }

                        if (isBackgroundChromium && isOccludedBefore && readBefore && prevOcc != null && extraTyped == 0)
                        {
                            if (string.Equals(prevOcc.BeforeValue, beforeNorm, StringComparison.Ordinal)
                                && string.Equals(prevOcc.Value, expectedNorm, StringComparison.Ordinal))
                            {
                                return new Dictionary<string, object>
                                {
                                    { "dispatched", false },
                                    { "duplicatePrevented", true },
                                    { "route", "background-chromium-wm-char" },
                                    { "fallbackUsed", true },
                                    { "verified", false },
                                    { "occluded", true },
                                    { "inputLikelyQueued", true },
                                    { "doNotRetryBlindly", true },
                                    { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() },
                                    { "observedValue", beforeVal ?? "" },
                                    { "requiresForegroundConfirmation", true },
                                    { "hint", "Prevented duplicate background typing: the exact same text was already dispatched to this 100%-occluded Chromium/Electron control while UIA ValuePattern remained frozen. Expose part of the window, launch the app with --disable-backgrounding-occluded-windows, or ask the user before calling window_activate." }
                                };
                            }
                        }
                        else if (!isOccludedBefore)
                        {
                            PendingOccludedWrites.Remove(occKey);
                            OccludedExtraTypedChars.Remove(hwndKey);
                            prevUpperLen = 0;
                            extraTyped = 0;
                        }

                        if (fgRoot == hwnd)
                        {
                            try { el.Element.SetFocus(); } catch { }
                            Thread.Sleep(35);
                        }
                        else
                        {
                            Inputs.FocusElementInBackground(hwnd, el);
                            Thread.Sleep(65);
                        }

                        bool clearedExisting = false;
                        int baseBeforeLen = (readBefore && !beforeIsEffectivelyEmpty) ? beforeVal.Length : 0;
                        int clearEstimate = Math.Max(baseBeforeLen, prevUpperLen);
                        if (extraTyped > 0)
                        {
                            clearEstimate = Math.Max(clearEstimate, prevUpperLen + extraTyped);
                            clearEstimate = Math.Max(clearEstimate, baseBeforeLen + extraTyped);
                        }
                        if (isOccludedBefore && clearEstimate > 0)
                            clearEstimate = Math.Min(1200, clearEstimate + 16);
                        if (clearEstimate > 0)
                        {
                            clearedExisting = Inputs.ClearFocusedTextInBackground(hwnd, el, clearEstimate, isOccludedBefore);
                            if (isOccludedBefore) OccludedExtraTypedChars.Remove(hwndKey);
                        }

                        Dictionary<string, object> typeRes = null;
                        if (!string.IsNullOrEmpty(targetStr))
                        {
                            typeRes = Inputs.TypeText(hwnd, targetStr, false, 1000, el);
                        }

                        // Poll UIA read-back until async Chromium/Electron render flushes queued WM_CHAR or value settles.
                        int maxSettleMs = Math.Min(1200, Math.Max(260, 200 + targetStr.Length * 2));
                        var settleSw = Stopwatch.StartNew();
                        string afterVal = null;
                        string afterNormFinal = "";
                        bool readAfter = false;
                        bool okAfter = false;
                        string lastObserved = null;
                        int stableReads = 0;
                        while (true)
                        {
                            readAfter = UiaEngine.TryReadValue(el.Element, out afterVal);
                            if (!readAfter) break;
                            string afterNorm = (afterVal ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
                            afterNormFinal = afterNorm;
                            if (string.Equals(afterNorm, expectedNorm, StringComparison.Ordinal))
                            {
                                okAfter = true;
                                break;
                            }
                            if (expectedNorm.Length == 0 && (afterNorm.Length == 0 || string.Equals(afterNorm, "\n", StringComparison.Ordinal)))
                            {
                                okAfter = true;
                                break;
                            }
                            if (expectedNorm.Length > 0 && string.Equals(afterNorm.TrimEnd('\n'), expectedNorm.TrimEnd('\n'), StringComparison.Ordinal))
                            {
                                okAfter = true;
                                break;
                            }
                            if (settleSw.ElapsedMilliseconds >= maxSettleMs) break;
                            if (string.Equals(afterVal, lastObserved, StringComparison.Ordinal))
                            {
                                stableReads++;
                                if (settleSw.ElapsedMilliseconds >= 180 && stableReads >= 5) break;
                            }
                            else
                            {
                                lastObserved = afterVal;
                                stableReads = 0;
                            }
                            Thread.Sleep(25);
                        }

                        bool fgChanged = fgBefore != Win32.GetForegroundWindow();
                        bool becameMinimized = Win32.IsIconic(hwnd);
                        bool isOccludedAfter = isBackgroundChromium && (becameMinimized || WindowDiscovery.IsWindowCompletelyOccluded(hwnd));
                        bool occludedUnverified = !okAfter && isBackgroundChromium && isOccludedAfter && !becameMinimized;

                        if (okAfter || !isOccludedAfter)
                        {
                            PendingOccludedWrites.Remove(occKey);
                            OccludedExtraTypedChars.Remove(hwndKey);
                        }
                        else if (occludedUnverified)
                        {
                            PendingOccludedWrites[occKey] = new OccludedWriteEntry
                            {
                                Value = expectedNorm,
                                BeforeValue = readAfter ? afterNormFinal : beforeNorm,
                                MaxDispatchedLen = expectedNorm.Length,
                                TimestampTicks = DateTime.UtcNow.Ticks
                            };
                        }

                        var resp = new Dictionary<string, object>
                        {
                            { "dispatched", true },
                            { "route", isBackgroundChromium ? "background-chromium-wm-char" : "accessibility+wm-char-fallback" },
                            { "fallbackUsed", true },
                            { "verified", okAfter },
                            { "foregroundChanged", fgChanged },
                            { "recipientHwnd", (typeRes != null && typeRes.ContainsKey("recipientHwnd")) ? typeRes["recipientHwnd"] : null },
                            { "observedValue", readAfter ? (afterVal ?? "") : null }
                        };
                        if (clearedExisting) resp["clearedExisting"] = true;
                        if (isOccludedBefore && clearEstimate > 0 && !okAfter) resp["clearMayBeIncomplete"] = true;
                        if (becameMinimized) resp["windowMinimized"] = true;
                        if (isOccludedAfter) resp["occluded"] = true;
                        if (occludedUnverified)
                        {
                            resp["inputLikelyQueued"] = true;
                            resp["doNotRetryBlindly"] = true;
                        }
                        if (!okAfter && fgRoot != hwnd)
                        {
                            resp["requiresForegroundConfirmation"] = true;
                            if (becameMinimized)
                            {
                                resp["hint"] = "Target window became minimized during background text input. Restore it in background (window_show) or ask the user before retrying.";
                            }
                            else if (occludedUnverified)
                            {
                                resp["hint"] = "Target Chromium/Electron window is 100% occluded by higher windows; Chromium pauses or lags UIA ValuePattern/paint updates while occluded, though posted input is likely already applied in the DOM. Do NOT blindly retry set_value (it will duplicate text). Expose part of the window, launch the app with --disable-backgrounding-occluded-windows, or ask the user before calling window_activate.";
                            }
                            else
                            {
                                resp["hint"] = "Background text input did not change the target control value. Do NOT call window_activate automatically; ask the user for confirmation in chat first.";
                            }
                        }
                        return resp;
                    }

                    return new Dictionary<string, object>
                    {
                        { "dispatched", true },
                        { "route", "accessibility" },
                        { "verified", string.Equals(observed, targetStr, StringComparison.Ordinal) },
                        { "foregroundChanged", fgBefore != Win32.GetForegroundWindow() },
                        { "observedValue", observed }
                    };
                }

                case "performAction":
                {
                    DesktopSession.RequireInteractive();
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    uint pid;
                    Win32.GetWindowThreadProcessId(hwnd, out pid);
                    DesktopSession.RequireControllable(pid);
                    var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), Str(p, "elementId", ""));
                    object arg = null;
                    p.TryGetValue("argument", out arg);
                    UiaEngine.PerformAction(el.Element, Str(p, "action", ""), arg);
                    return new Dictionary<string, object> { { "dispatched", true }, { "route", "accessibility" } };
                }

                case "screenshot":
                {
                    string outputPath = Str(p, "outputPath", "");
                    if (string.IsNullOrEmpty(outputPath)) throw new NativeFailure("INVALID_ARGUMENT", "outputPath is required.");
                    int maxLongEdge = IntVal(p, "maxLongEdge", 1600);
                    bool fullScreen = BoolVal(p, "fullScreen", false);
                    bool som = BoolVal(p, "som", false);
                    if (fullScreen) return CaptureEngine.CaptureScreen(outputPath, maxLongEdge);
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    SnapshotState somSnap = null;
                    if (som)
                    {
                        bool dummyTrunc, dummyUnreadable;
                        somSnap = UiaEngine.CaptureTree(hwnd, 600, 16, false, false, 0, null, "", out dummyTrunc, out dummyUnreadable);
                        Snapshots[hwnd] = somSnap;
                    }
                    return CaptureEngine.CaptureWindow(hwnd, outputPath, maxLongEdge, somSnap);
                }

                case "click":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    string elementId = Str(p, "elementId", "");
                    double x, y;
                    bool relative = BoolVal(p, "relative", false);
                    if (!string.IsNullOrEmpty(elementId))
                    {
                        var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), elementId);
                        if (!el.HasCenter) throw new NativeFailure("UNSUPPORTED", "Element has no bounding rectangle for pointer click.");
                        x = el.CenterX;
                        y = el.CenterY;
                        relative = false;
                    }
                    else
                    {
                        x = DoubleVal(p, "x", -1);
                        y = DoubleVal(p, "y", -1);
                    }
                    string button = Str(p, "mouseButton", "left");
                    int count = Math.Max(1, Math.Min(3, IntVal(p, "clickCount", 1)));
                    int holdMs = Math.Max(0, Math.Min(5000, IntVal(p, "holdMs", 0)));
                    bool sys = BoolVal(p, "useSystemInput", false);
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.Click(hwnd, x, y, relative, button, count, StrArray(p, "modifiers"), holdMs, sys, maxWaitMs);
                }

                case "mouseMove":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    string elementId = Str(p, "elementId", "");
                    double x, y;
                    bool relative = BoolVal(p, "relative", false);
                    if (!string.IsNullOrEmpty(elementId))
                    {
                        var el = ResolveElement(hwnd, Str(p, "snapshotId", ""), elementId);
                        if (!el.HasCenter) throw new NativeFailure("UNSUPPORTED", "Element has no bounding rectangle.");
                        x = el.CenterX;
                        y = el.CenterY;
                        relative = false;
                    }
                    else
                    {
                        x = DoubleVal(p, "x", -1);
                        y = DoubleVal(p, "y", -1);
                    }
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.MouseMove(hwnd, x, y, relative, BoolVal(p, "useSystemInput", false), maxWaitMs);
                }

                case "drag":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.Drag(hwnd,
                        DoubleVal(p, "fromX", -1), DoubleVal(p, "fromY", -1),
                        DoubleVal(p, "toX", -1), DoubleVal(p, "toY", -1),
                        BoolVal(p, "relative", false),
                        Str(p, "mouseButton", "left"),
                        IntVal(p, "durationMs", 250),
                        IntVal(p, "steps", 12),
                        BoolVal(p, "useSystemInput", false),
                        maxWaitMs);
                }

                case "scroll":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.Scroll(hwnd,
                        DoubleVal(p, "x", 500), DoubleVal(p, "y", 500),
                        BoolVal(p, "relative", true),
                        IntVal(p, "deltaLinesX", 0), IntVal(p, "deltaLinesY", 0),
                        BoolVal(p, "useSystemInput", false),
                        maxWaitMs);
                }

                case "typeText":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    bool sys = BoolVal(p, "useSystemInput", false);
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    var res = Inputs.TypeText(hwnd, Str(p, "text", ""), sys, maxWaitMs);
                    if (!sys && res != null && res.ContainsKey("occluded") && res["occluded"] is bool && (bool)res["occluded"])
                    {
                        int chars = (res.ContainsKey("chars") && res["chars"] is int) ? (int)res["chars"] : 0;
                        if (chars > 0)
                        {
                            long hwndKey = hwnd.ToInt64();
                            int prevExtra = 0;
                            OccludedExtraTypedChars.TryGetValue(hwndKey, out prevExtra);
                            OccludedExtraTypedChars[hwndKey] = Math.Min(2000, prevExtra + chars);
                        }
                    }
                    return res;
                }

                case "paste":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    string text = Str(p, "text", "");
                    bool restore = BoolVal(p, "restoreClipboard", true);
                    bool sys = BoolVal(p, "useSystemInput", false);
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    var res = Sta.Invoke(delegate { return Inputs.Paste(hwnd, text, restore, sys, maxWaitMs); });
                    if (!sys && !string.IsNullOrEmpty(text) && WindowDiscovery.IsWindowCompletelyOccluded(hwnd))
                    {
                        long hwndKey = hwnd.ToInt64();
                        int prevExtra = 0;
                        OccludedExtraTypedChars.TryGetValue(hwndKey, out prevExtra);
                        OccludedExtraTypedChars[hwndKey] = Math.Min(2000, prevExtra + text.Length);
                    }
                    return res;
                }

                case "pressKey":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.PressKey(hwnd, Str(p, "key", ""), StrArray(p, "modifiers"), BoolVal(p, "useSystemInput", false), maxWaitMs);
                }

                case "sendKeyEvent":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.SendKeyEvent(hwnd, Str(p, "key", ""), Str(p, "direction", "down"), BoolVal(p, "useSystemInput", false), maxWaitMs);
                }

                case "toggleMouse":
                {
                    IntPtr hwnd = WindowDiscovery.ParseWindowId(Str(p, "windowId", ""));
                    int maxWaitMs = Math.Max(50, Math.Min(30000, IntVal(p, "maxWaitMs", 8000)));
                    return Inputs.ToggleMouse(hwnd, Str(p, "mouseButton", "left"), Str(p, "direction", "down"), BoolVal(p, "useSystemInput", false), maxWaitMs);
                }

                case "releaseHeldInputs":
                {
                    int released = Inputs.ReleaseAllHeld();
                    return new Dictionary<string, object> { { "released", released } };
                }

                case "reset":
                {
                    int released = Inputs.ReleaseAllHeld();
                    Snapshots.Clear();
                    FullSnapshots.Clear();
                    PendingOccludedWrites.Clear();
                    OccludedExtraTypedChars.Clear();
                    DesktopActivityMonitor.Instance.ClearEmergencyStop();
                    return new Dictionary<string, object> { { "ok", true }, { "releasedInputs", released } };
                }

                default:
                    throw new NativeFailure("UNSUPPORTED", "Unknown native method: " + method);
            }
        }

        private static readonly object StdoutLock = new object();

        private static void WriteStdout(string jsonLine)
        {
            lock (StdoutLock)
            {
                Console.WriteLine(jsonLine);
                Console.Out.Flush();
            }
        }

        [MTAThread]
        private static int Main(string[] args)
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);
            try { Win32.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch { }

            DesktopActivityMonitor.Instance.OnEmergencyStop = delegate(string trigger, int count)
            {
                try { Inputs.ReleaseAllHeld(); }
                catch { }
                var evt = new Dictionary<string, object>
                {
                    { "event", "emergency_stop" },
                    { "trigger", trigger },
                    { "count", count }
                };
                try { WriteStdout(Json.Serialize(evt)); }
                catch { }
            };

            try
            {
                string line;
                while ((line = Console.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string id = "";
                    try
                    {
                        var req = Json.DeserializeObject(line) as IDictionary<string, object>;
                        if (req == null) throw new NativeFailure("INVALID_REQUEST", "Request must be a JSON object.");
                        id = Str(req, "id", "");
                        string method = Str(req, "method", "");
                        object rawParams = null;
                        req.TryGetValue("params", out rawParams);
                        var p = rawParams as IDictionary<string, object> ?? new Dictionary<string, object>();

                        object result = Dispatch(method, p);
                        var okResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", true },
                            { "result", result }
                        };
                        WriteStdout(Json.Serialize(okResp));
                    }
                    catch (NativeFailure nf)
                    {
                        var errResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", false },
                            { "error", new Dictionary<string, object> { { "code", nf.Code }, { "message", nf.Message } } }
                        };
                        WriteStdout(Json.Serialize(errResp));
                    }
                    catch (ElementNotEnabledException ex)
                    {
                        var errResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", false },
                            { "error", new Dictionary<string, object> { { "code", "ELEMENT_DISABLED" }, { "message", ex.Message } } }
                        };
                        WriteStdout(Json.Serialize(errResp));
                    }
                    catch (ElementNotAvailableException ex)
                    {
                        var errResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", false },
                            { "error", new Dictionary<string, object> { { "code", "ELEMENT_GONE" }, { "message", ex.Message } } }
                        };
                        WriteStdout(Json.Serialize(errResp));
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        var errResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", false },
                            { "error", new Dictionary<string, object> { { "code", "PERMISSION_DENIED" }, { "message", ex.Message } } }
                        };
                        WriteStdout(Json.Serialize(errResp));
                    }
                    catch (Exception ex)
                    {
                        string mappedCode = "NATIVE_ERROR";
                        if (ex is InvalidOperationException) mappedCode = "UNSUPPORTED";
                        var errResp = new Dictionary<string, object>
                        {
                            { "id", id },
                            { "ok", false },
                            { "error", new Dictionary<string, object> { { "code", mappedCode }, { "message", ex.Message } } }
                        };
                        WriteStdout(Json.Serialize(errResp));
                    }
                }
            }
            finally
            {
                Inputs.ReleaseAllHeld();
                DesktopActivityMonitor.Instance.Dispose();
                Sta.Dispose();
            }
            return 0;
        }
    }
}
