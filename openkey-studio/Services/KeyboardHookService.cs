using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenKeyStudio.Models;

namespace OpenKeyStudio.Services;

public sealed class KeyboardHookService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const uint WINEVENT_OUTOFCONTEXT = 0;
    private const uint WINEVENT_SKIPOWNPROCESS = 2;
    private const uint EVENT_SYSTEM_FOREGROUND = 3;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;

    private const int WM_IME_CONTROL = 0x0283;
    private const int IMC_GETOPENSTATUS = 0x0005;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    private const uint MASK_SHIFT = 0x01;
    private const uint MASK_CONTROL = 0x02;
    private const uint MASK_ALT = 0x04;
    private const uint MASK_CAPITAL = 0x08;
    private const uint MASK_WIN = 0x20;

    private const int VK_BACK = 0x08;
    private const int VK_TAB = 0x09;
    private const int VK_RETURN = 0x0D;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_CAPITAL = 0x14;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private const int ANDROID_KEYCODE_ENTER = 66;
    private const int ANDROID_KEYCODE_DEL = 67;
    private const int ANDROID_KEYCODE_PASTE = 279;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public MOUSEINPUT mi;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern int ToUnicode(uint wVirtKey, uint wScanCode, byte[] lpKeyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags);

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint SMTO_BLOCK = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    private const uint WM_QUIT = 0x0012;
    private const uint WM_APP_REEVALUATE = 0x8001;
    private const uint WM_APP_TOGGLE_LANG = 0x8002;

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    private static readonly HashSet<string> ChromiumExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "brave.exe", "msedge.exe", "coccoc.exe", "browser.exe", "opera.exe", "vivaldi.exe"
    };

    private static readonly HashSet<string> FirefoxExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox.exe"
    };

    private readonly AppConfig _config;
    private readonly LdConnection _ldConn;
    private readonly SynchronizationContext _uiSync;
    private readonly HashSet<uint> _swallowedKeyUps = new();

    private IntPtr _kbHook;
    private IntPtr _mouseHook;
    private IntPtr _winEventHook;
    private HookProc? _kbProc;
    private HookProc? _mouseProc;
    private WinEventDelegate? _winEventProc;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private readonly ManualResetEventSlim _hookStarted = new(false);
    private readonly ConcurrentQueue<string> _diagQueue = new();
    private long _lastDiagFlushTick;
    private static readonly string DiagLogPath = Path.Combine(AppConfig.AppDataDir, "hook-diag.log");

    private uint _modFlags = 0;
    private uint _peakComboFlags = 0;
    private bool _comboUsedNonModifier = false;

    private IntPtr _cachedHwnd = IntPtr.Zero;
    private string _cachedExe = "";
    private bool _currentAppBypassed = false;
    private bool? _savedLanguageBeforeSpecial = null;

    // Laban Key-style smart typing & autocorrect state
    private readonly StringBuilder _emittedWord = new(64);
    private bool _pendingCapitalize = true;
    private char _lastSentencePunct = '\0';
    private bool _lastWasWordSpace = false;
    private long _lastSpaceTick = 0;

    public string CurrentAppExe => _cachedExe;
    public bool IsCurrentAppBypassed => _currentAppBypassed;
    public bool IsLdPlayerForeground => EmulatorCatalog.IsEmulatorExe(_cachedExe);

    public event Action? StateChanged;

    public KeyboardHookService(AppConfig config, LdConnection ldConn, SynchronizationContext uiSync)
    {
        _config = config;
        _ldConn = ldConn;
        _uiSync = uiSync;
    }

    public void Start()
    {
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_init();
            SyncEngineConfig();
        }

        // Dedicated high-priority STA message loop for LL hooks so UI/icon loading never freezes mouse or keyboard.
        _hookThread = new Thread(HookThreadMain)
        {
            IsBackground = true,
            Name = "OpenKeyStudioHookThread",
            Priority = ThreadPriority.Highest
        };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();
        _hookStarted.Wait(2000);
    }

    private void HookThreadMain()
    {
        _hookThreadId = GetCurrentThreadId();
        // Force creation of the Win32 thread message queue before signaling ready
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        _kbProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _winEventProc = WinEventCallback;

        IntPtr hMod = GetModuleHandle(null);
        _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
        _winEventHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _winEventProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        ApplyAppRulesForExecutable(RefreshForegroundApp(forceEvaluate: true));
        _hookStarted.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.hwnd == IntPtr.Zero)
            {
                if (msg.message == WM_APP_REEVALUATE)
                {
                    ApplyAppRulesForExecutable(_cachedExe);
                    NotifyStateChanged();
                    continue;
                }
                if (msg.message == WM_APP_TOGGLE_LANG)
                {
                    ToggleLanguageCore();
                    continue;
                }
            }
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (_winEventHook != IntPtr.Zero) UnhookWinEvent(_winEventHook);
        if (_kbHook != IntPtr.Zero) UnhookWindowsHookEx(_kbHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _winEventHook = IntPtr.Zero;
        _kbHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
        _hookThreadId = 0;
    }

    public void SyncEngineConfig()
    {
        var cfg = new NativeEngine.OkConfig
        {
            Language = _config.VietnameseEnabled ? 1 : 0,
            InputType = _config.InputType,
            CodeTable = _config.CodeTable,
            FreeMark = _config.FreeMark ? 1 : 0,
            CheckSpelling = _config.CheckSpelling ? 1 : 0,
            UseModernOrthography = _config.UseModernOrthography ? 1 : 0,
            QuickTelex = 0,
            RestoreIfWrongSpelling = _config.RestoreIfWrongSpelling ? 1 : 0,
            UseMacro = _config.UseMacro ? 1 : 0,
            UseMacroInEnglishMode = _config.UseMacro ? 1 : 0,
            AutoCapsMacro = 0,
            UpperCaseFirstChar = 0,
            AllowConsonantZFWJ = 0,
            QuickStartConsonant = 0,
            QuickEndConsonant = 0,
            TempOffSpelling = 0,
            TempOffOpenKey = 0
        };
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_set_config(ref cfg);
        }
    }

    public void ReevaluateForegroundRules()
    {
        if (_hookThreadId != 0 && Thread.CurrentThread != _hookThread)
        {
            PostThreadMessage(_hookThreadId, WM_APP_REEVALUATE, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        ApplyAppRulesForExecutable(_cachedExe);
        NotifyStateChanged();
    }

    public void ToggleLanguage()
    {
        if (_hookThreadId != 0 && Thread.CurrentThread != _hookThread)
        {
            PostThreadMessage(_hookThreadId, WM_APP_TOGGLE_LANG, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        ToggleLanguageCore();
    }

    private void ToggleLanguageCore()
    {
        _config.VietnameseEnabled = !_config.VietnameseEnabled;
        SyncEngineConfig();
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_reset_session();
        }
        ResetSmartTypingState(clearPendingCap: false);
        _uiSync.Post(_ => _config.Save(), null);
        NotifyStateChanged();
    }

    private void ResetSmartTypingState(bool clearPendingCap = true)
    {
        _emittedWord.Clear();
        _lastWasWordSpace = false;
        _lastSentencePunct = '\0';
        if (clearPendingCap)
        {
            _pendingCapitalize = false;
        }
    }

    private SpecialAppRule? FindSpecialRule(string exe)
    {
        if (!_config.UseSpecialAppRules || string.IsNullOrEmpty(exe)) return null;
        foreach (var rule in _config.SpecialRules)
        {
            if (rule.ProcessExe.Equals(exe, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }
        return null;
    }

    private void ApplyAppRulesForExecutable(string exe)
    {
        _currentAppBypassed = false;
        if (string.IsNullOrEmpty(exe) || exe.Equals("OpenKeyStudio.exe", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Explicit Special App Rules ("Truong hop dac biet")
        var special = FindSpecialRule(exe);
        if (special != null)
        {
            _savedLanguageBeforeSpecial ??= _config.VietnameseEnabled;
            if (special.Mode == SpecialAppMode.BypassHook)
            {
                _currentAppBypassed = true;
                return;
            }
            bool targetVn = special.Mode == SpecialAppMode.ForceVietnamese;
            if (_config.VietnameseEnabled != targetVn)
            {
                _config.VietnameseEnabled = targetVn;
                SyncEngineConfig();
            }
            return;
        }

        // Leaving a special rule app -> restore previous language
        if (_savedLanguageBeforeSpecial.HasValue)
        {
            bool restored = _savedLanguageBeforeSpecial.Value;
            _savedLanguageBeforeSpecial = null;
            if (_config.VietnameseEnabled != restored)
            {
                _config.VietnameseEnabled = restored;
                SyncEngineConfig();
            }
        }
    }

    private void NotifyStateChanged()
    {
        _uiSync.Post(_ => StateChanged?.Invoke(), null);
    }

    private void WinEventCallback(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (eventType == EVENT_SYSTEM_FOREGROUND || eventType == EVENT_SYSTEM_MINIMIZEEND)
        {
            RefreshForegroundApp(forceEvaluate: false);
        }
    }

    private static (string exe, string? fullPath) ResolveExecutableFromWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return ("", null);

        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0)
                {
                    string path = sb.ToString(0, size);
                    return (Path.GetFileName(path), path);
                }
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        return ("", null);
    }

    private static bool IsTransientShellWindow(IntPtr hwnd, string exe)
    {
        if (!exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return false;
        var cls = new StringBuilder(128);
        if (GetClassName(hwnd, cls, cls.Capacity) <= 0) return true;
        string c = cls.ToString();
        // Ignore taskbar, system tray, Alt+Tab overlay & Start menu popups so switching back to games/apps stays stable
        return c is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
            or "TaskListThumbnailWnd" or "MultitaskingViewFrame" or "Windows.UI.Core.CoreWindow";
    }

    private string RefreshForegroundApp(bool forceEvaluate)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return _cachedExe;
        if (!forceEvaluate && hwnd == _cachedHwnd && !string.IsNullOrEmpty(_cachedExe)) return _cachedExe;

        var (exe, fullPath) = ResolveExecutableFromWindow(hwnd);
        if (string.IsNullOrEmpty(exe))
        {
            return _cachedExe;
        }

        if (!string.IsNullOrEmpty(fullPath))
        {
            string exeCopy = exe;
            string pathCopy = fullPath;
            _ = Task.Run(() => AppIconHelper.RegisterExePath(exeCopy, pathCopy));
        }

        if (!forceEvaluate && IsTransientShellWindow(hwnd, exe))
        {
            return _cachedExe;
        }

        _cachedHwnd = hwnd;

        if (forceEvaluate || !exe.Equals(_cachedExe, StringComparison.OrdinalIgnoreCase))
        {
            _cachedExe = exe;
            lock (NativeEngine.SyncLock)
            {
                NativeEngine.ok_reset_session();
            }
            ResetSmartTypingState(clearPendingCap: false);
            _pendingCapitalize = true;
            _swallowedKeyUps.Clear();
            ApplyAppRulesForExecutable(exe);
            if (EmulatorCatalog.IsEmulatorExe(exe))
            {
                _ldConn.SetPreferredEmulator(exe);
            }
            NotifyStateChanged();
        }
        return _cachedExe;
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN)
            {
                lock (NativeEngine.SyncLock)
                {
                    NativeEngine.ok_mouse_down();
                }
                // Left-clicking into an input field usually begins a new message/sentence;
                // right/middle click keeps cursor neutral without forcing uppercase.
                ResetSmartTypingState(clearPendingCap: msg != WM_LBUTTONDOWN);
                if (msg == WM_LBUTTONDOWN)
                {
                    _pendingCapitalize = true;
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static bool IsModifierVk(uint vk) => vk is VK_SHIFT or VK_LSHIFT or VK_RSHIFT
        or VK_CONTROL or VK_LCONTROL or VK_RCONTROL
        or VK_MENU or VK_LMENU or VK_RMENU
        or VK_LWIN or VK_RWIN;

    private void UpdateModifierFlags(uint vk, bool isKeyDown, bool isKeyUp)
    {
        // Read live OS states first
        uint flags = 0;
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) flags |= MASK_SHIFT;
        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) flags |= MASK_CONTROL;
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0) flags |= MASK_ALT;
        if (((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0) || ((GetAsyncKeyState(VK_RWIN) & 0x8000) != 0)) flags |= MASK_WIN;
        if ((GetKeyState(VK_CAPITAL) & 1) != 0) flags |= MASK_CAPITAL;

        // Also explicitly apply the current LL hook key edge in case GetAsyncKeyState lags 1 tick
        uint mask = vk switch
        {
            VK_SHIFT or VK_LSHIFT or VK_RSHIFT => MASK_SHIFT,
            VK_CONTROL or VK_LCONTROL or VK_RCONTROL => MASK_CONTROL,
            VK_MENU or VK_LMENU or VK_RMENU => MASK_ALT,
            VK_LWIN or VK_RWIN => MASK_WIN,
            _ => 0
        };
        if (mask != 0)
        {
            if (isKeyDown) flags |= mask;
            else if (isKeyUp) flags &= ~mask;
        }
        _modFlags = flags;
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        long tStart = Stopwatch.GetTimestamp();
        IntPtr ret = KeyboardHookCallbackCore(nCode, wParam, lParam);
        double elapsedMs = (Stopwatch.GetTimestamp() - tStart) * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs >= 5.0)
        {
            QueueDiag($"slow_hook={elapsedMs:F1}ms exe={_cachedExe}");
        }
        return ret;
    }

    private IntPtr KeyboardHookCallbackCore(int nCode, IntPtr wParam, IntPtr lParam)
    {

        var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        if (info.dwExtraInfo != IntPtr.Zero)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        int msg = wParam.ToInt32();
        bool isKeyDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
        bool isKeyUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

        if (isKeyUp && _swallowedKeyUps.Remove(info.vkCode))
        {
            return (IntPtr)(-1);
        }

        uint prevModOnly = _modFlags & (MASK_CONTROL | MASK_SHIFT | MASK_ALT | MASK_WIN);
        UpdateModifierFlags(info.vkCode, isKeyDown, isKeyUp);
        uint curModOnly = _modFlags & (MASK_CONTROL | MASK_SHIFT | MASK_ALT | MASK_WIN);

        // Handle Ctrl + Shift switching (EVKey-style: press Ctrl+Shift cleanly, triggers on release)
        if (IsModifierVk(info.vkCode))
        {
            if (isKeyDown)
            {
                if (prevModOnly == 0)
                {
                    _comboUsedNonModifier = false;
                    _peakComboFlags = 0;
                }
                _peakComboFlags |= curModOnly;
            }
            else if (isKeyUp)
            {
                if (_config.SwitchHotkey == 0 && !_comboUsedNonModifier &&
                    _peakComboFlags == (MASK_CONTROL | MASK_SHIFT) &&
                    curModOnly != (MASK_CONTROL | MASK_SHIFT))
                {
                    _peakComboFlags = 0;
                    _comboUsedNonModifier = true; // prevent double trigger when releasing 2nd modifier
                    ToggleLanguage();
                }
                else if (curModOnly == 0)
                {
                    _peakComboFlags = 0;
                    _comboUsedNonModifier = false;
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (!isKeyDown)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        _comboUsedNonModifier = true;
        _peakComboFlags = 0;

        bool ctrl = (_modFlags & MASK_CONTROL) != 0;
        bool alt = (_modFlags & MASK_ALT) != 0;
        bool win = (_modFlags & MASK_WIN) != 0;
        bool shift = (_modFlags & MASK_SHIFT) != 0;
        bool caps = (_modFlags & MASK_CAPITAL) != 0;

        // Alt + Z switch hotkey
        if (_config.SwitchHotkey == 1 && alt && !ctrl && !win && info.vkCode == (uint)Keys.Z)
        {
            ToggleLanguage();
            _swallowedKeyUps.Add(info.vkCode);
            return (IntPtr)(-1);
        }

        string exe = RefreshForegroundApp(forceEvaluate: false);
        if (_currentAppBypassed)
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        // Ignore only when a CJK keyboard layout (JP/KO/ZH) is active and its IME pad is open.
        // Never block WH_KEYBOARD_LL with synchronous SendMessage on busy US/VI windows.
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && !EmulatorCatalog.IsEmulatorExe(exe) && IsCjkImeOpenFast(fg))
        {
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        bool useLdSocket = EmulatorCatalog.IsEmulatorExe(exe)
            && _config.LdBridgeEnabled
            && _ldConn.IsConnected
            && (_config.LdForceSocketMode || _ldConn.IsTextFieldActive);

        // Instant Ctrl+V paste on LDPlayer via 1-channel socket
        if (useLdSocket && _config.LdInstantClipboardPaste && ctrl && !alt && !win && info.vkCode == (uint)Keys.V)
        {
            lock (NativeEngine.SyncLock) { NativeEngine.ok_reset_session(); }
            PostLdClipboardPaste();
            _swallowedKeyUps.Add(info.vkCode);
            return (IntPtr)(-1);
        }

        if (ctrl || alt || win)
        {
            lock (NativeEngine.SyncLock) { NativeEngine.ok_reset_session(); }
            ResetSmartTypingState(clearPendingCap: true);
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (!_config.VietnameseEnabled && !_config.UseMacro)
        {
            ResetSmartTypingState(clearPendingCap: true);
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        // Laban Key: Double-Space after a word -> ". " (only in Vietnamese mode)
        if (_config.VietnameseEnabled && _config.DoubleSpaceToPeriod &&
            info.vkCode == VK_SPACE && !shift &&
            _lastWasWordSpace && (Environment.TickCount64 - _lastSpaceTick <= 550))
        {
            _lastWasWordSpace = false;
            _lastSentencePunct = '\0';
            _emittedWord.Clear();
            _pendingCapitalize = _config.AutoCapitalizeSentence;
            lock (NativeEngine.SyncLock) { NativeEngine.ok_reset_session(); }

            if (useLdSocket)
            {
                _ldConn.SendCommit(1, ". ");
            }
            else
            {
                SendCombinedInputs(false, 1, ". ", 0);
            }

            _swallowedKeyUps.Add(info.vkCode);
            return (IntPtr)(-1);
        }

        bool isLetter = info.vkCode >= (uint)Keys.A && info.vkCode <= (uint)Keys.Z;
        bool autoCapsInjected = _config.VietnameseEnabled && _config.AutoCapitalizeSentence
            && _pendingCapitalize && isLetter && !shift && !caps;
        bool effectiveShift = shift || autoCapsInjected;

        if (!IsNonConsumingNavOrModifier(info.vkCode))
        {
            _pendingCapitalize = false;
        }

        byte capsStatus = (byte)((effectiveShift && caps) ? 0 : (effectiveShift ? 1 : (caps ? 2 : 0)));
        NativeEngine.OkResult res;
        lock (NativeEngine.SyncLock)
        {
            NativeEngine.ok_handle_key((ushort)info.vkCode, capsStatus, 0, effectiveShift ? 1 : 0, out res);
        }

        string? autoCorrectFixed = null;
        int autoCorrectDel = 0;
        string autoCorrectReplace = "";
        char? delimChar = GetDelimiterChar(info.vkCode, shift);

        UpdateSmartStateAndCheckSpelling(info.vkCode, isLetter, effectiveShift, caps, delimChar, res,
            out autoCorrectFixed, out autoCorrectDel, out autoCorrectReplace);

        if (useLdSocket)
        {
            return HandleLdPlayerResult(info.vkCode, info.scanCode, effectiveShift, caps, res,
                delimChar, autoCorrectFixed != null, autoCorrectDel, autoCorrectReplace,
                nCode, wParam, lParam);
        }

        return HandleWindowsResult(exe, info.vkCode, autoCapsInjected, res,
            autoCorrectFixed != null, autoCorrectDel, autoCorrectReplace,
            nCode, wParam, lParam);
    }

    private static bool IsNonConsumingNavOrModifier(uint vk) =>
        vk == VK_CAPITAL || IsModifierVk(vk);

    private static char? GetDelimiterChar(uint vk, bool shift) => vk switch
    {
        VK_SPACE => ' ',
        VK_RETURN => '\n',
        0xBE when !shift => '.',
        0xBC when !shift => ',',
        0xBA => shift ? ':' : ';',
        0xBF when shift => '?',
        0x31 when shift => '!',
        _ => null
    };

    private void UpdateSmartStateAndCheckSpelling(
        uint vk, bool isLetter, bool effectiveShift, bool caps, char? delimChar,
        NativeEngine.OkResult res,
        out string? fixedWord, out int delCount, out string replaceText)
    {
        fixedWord = null;
        delCount = 0;
        replaceText = "";

        bool isDelimiterNeutralOrRestore = res.Code == NativeEngine.CodeDoNothing
            || (res.Code == NativeEngine.CodeBreakWord && res.BackspaceCount == 0 && res.Utf16Len == 0)
            || (delimChar.HasValue && (res.Code == NativeEngine.CodeBreakWord
                || res.Code == NativeEngine.CodeRestore
                || res.Code == NativeEngine.CodeRestoreAndStartNewSession));

        if (isDelimiterNeutralOrRestore)
        {
            if (vk == VK_BACK)
            {
                if (_emittedWord.Length > 0) _emittedWord.Length--;
                _lastWasWordSpace = false;
                _lastSentencePunct = '\0';
                return;
            }

            if (delimChar.HasValue)
            {
                bool hadWord = _emittedWord.Length > 0;
                if (_config.VietnameseEnabled && _config.AutoFixSpelling && _emittedWord.Length >= 2)
                {
                    string oldWord = _emittedWord.ToString();
                    string? candidate = VietnameseAutoCorrect.TryFixWord(oldWord);
                    if (candidate != null && !string.Equals(candidate, oldWord, StringComparison.Ordinal))
                    {
                        int prefix = 0;
                        while (prefix < oldWord.Length && prefix < candidate.Length && oldWord[prefix] == candidate[prefix])
                        {
                            prefix++;
                        }
                        delCount = oldWord.Length - prefix;
                        replaceText = candidate.Substring(prefix);
                        fixedWord = candidate;
                        lock (NativeEngine.SyncLock) { NativeEngine.ok_reset_session(); }
                    }
                }

                // If AutoFix did NOT intervene and OpenKey restored/expanded, don't lose punctuation/capitalization handling
                if (fixedWord == null && (res.Code == NativeEngine.CodeRestore || res.Code == NativeEngine.CodeRestoreAndStartNewSession))
                {
                    hadWord = res.Utf16Len > 0 || hadWord;
                }

                _emittedWord.Clear();

                char dc = delimChar.Value;
                if (dc == ' ')
                {
                    _lastWasWordSpace = hadWord;
                    _lastSpaceTick = Environment.TickCount64;
                    if (_lastSentencePunct is '.' or '!' or '?')
                    {
                        _pendingCapitalize = true;
                    }
                    _lastSentencePunct = '\0';
                }
                else if (dc is '.' or '!' or '?')
                {
                    _lastSentencePunct = dc;
                    _lastWasWordSpace = false;
                }
                else if (dc == '\n')
                {
                    _pendingCapitalize = true;
                    _lastWasWordSpace = false;
                    _lastSentencePunct = '\0';
                }
                else
                {
                    _lastSentencePunct = '\0';
                    _lastWasWordSpace = false;
                }
                return;
            }

            if (isLetter)
            {
                bool upper = effectiveShift ^ caps;
                char ch = (char)((upper ? 'A' : 'a') + (vk - (uint)Keys.A));
                if (_emittedWord.Length < 48) _emittedWord.Append(ch);
                _lastWasWordSpace = false;
                _lastSentencePunct = '\0';
            }
            else if (vk == VK_TAB)
            {
                ResetSmartTypingState(clearPendingCap: false);
                _pendingCapitalize = true;
            }
            else if (vk != VK_CAPITAL)
            {
                ResetSmartTypingState(clearPendingCap: vk is VK_ESCAPE || (vk >= (uint)Keys.Prior && vk <= (uint)Keys.Down));
            }
            return;
        }

        // OpenKey modified buffer (WillProcess, Restore, ReplaceMacro, etc.)
        int rm = Math.Min(res.BackspaceCount, _emittedWord.Length);
        if (rm > 0) _emittedWord.Length -= rm;

        string committed = res.GetText();
        if (res.Code == NativeEngine.CodeWillProcess)
        {
            if (_emittedWord.Length + committed.Length <= 48)
            {
                _emittedWord.Append(committed);
            }
            _lastWasWordSpace = false;
            _lastSentencePunct = '\0';
        }
        else
        {
            // Macro expansion or restore ended the current word
            _emittedWord.Clear();
            _lastWasWordSpace = false;
            if (delimChar == ' ' && _lastSentencePunct is '.' or '!' or '?')
            {
                _pendingCapitalize = true;
            }
            else if (res.AppendControlVk == VK_RETURN || delimChar == '\n')
            {
                _pendingCapitalize = true;
            }
            _lastSentencePunct = delimChar is '.' or '!' or '?' ? delimChar.Value : '\0';
        }
    }

    private IntPtr HandleLdPlayerResult(uint vk, uint scanCode, bool shift, bool caps,
        NativeEngine.OkResult res, char? delimChar,
        bool hasAutoFix, int autoFixDel, string autoFixReplace,
        int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (hasAutoFix)
        {
            if (delimChar == '\n')
            {
                _ldConn.SendCommit(autoFixDel, autoFixReplace);
                _ldConn.SendKey(ANDROID_KEYCODE_ENTER);
            }
            else
            {
                _ldConn.SendCommit(autoFixDel, autoFixReplace + (delimChar?.ToString() ?? ""));
            }
            _swallowedKeyUps.Add(vk);
            return (IntPtr)(-1);
        }

        if (res.Code == NativeEngine.CodeDoNothing || (res.Code == NativeEngine.CodeBreakWord && res.BackspaceCount == 0 && res.Utf16Len == 0))
        {

            if (vk == VK_BACK)
            {
                _ldConn.SendKey(ANDROID_KEYCODE_DEL);
                _swallowedKeyUps.Add(vk);
                return (IntPtr)(-1);
            }
            if (vk == VK_RETURN)
            {
                _ldConn.SendKey(ANDROID_KEYCODE_ENTER);
                _swallowedKeyUps.Add(vk);
                return (IntPtr)(-1);
            }
            if (vk == VK_SPACE)
            {
                _ldConn.SendCommit(0, " ");
                _swallowedKeyUps.Add(vk);
                return (IntPtr)(-1);
            }

            if (vk != VK_CAPITAL && vk != VK_TAB && vk != VK_ESCAPE &&
                !(vk >= (uint)Keys.Prior && vk <= (uint)Keys.Down) &&
                !(vk >= (uint)Keys.F1 && vk <= (uint)Keys.F24))
            {
                byte[] kbState = new byte[256];
                if (shift) kbState[VK_SHIFT] = 0x80;
                if (caps) kbState[VK_CAPITAL] = 0x01;
                var sb = new StringBuilder(4);
                int rc = ToUnicode(vk, scanCode, kbState, sb, sb.Capacity, 0);
                if (rc > 0)
                {
                    string s = sb.ToString(0, rc);
                    if (!char.IsControl(s[0]))
                    {
                        _ldConn.SendCommit(0, s);
                        _swallowedKeyUps.Add(vk);
                        return (IntPtr)(-1);
                    }
                }
            }

            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        _ldConn.SendCommit(res.BackspaceCount, res.GetText());
        if (res.AppendControlVk != 0)
        {
            if (res.AppendControlVk == VK_RETURN) _ldConn.SendKey(ANDROID_KEYCODE_ENTER);
            else if (res.AppendControlVk == VK_BACK) _ldConn.SendKey(ANDROID_KEYCODE_DEL);
            else SendCombinedInputs(false, 0, null, res.AppendControlVk);
        }
        _swallowedKeyUps.Add(vk);
        return (IntPtr)(-1);
    }

    private IntPtr HandleWindowsResult(string exe, uint vk, bool autoCapsInjected, NativeEngine.OkResult res,
        bool hasAutoFix, int autoFixDel, string autoFixReplace,
        int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (hasAutoFix)
        {
            SendCombinedInputs(useShiftLeft: false, autoFixDel, autoFixReplace, 0);
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        if (res.Code == NativeEngine.CodeDoNothing || (res.Code == NativeEngine.CodeBreakWord && res.BackspaceCount == 0 && res.Utf16Len == 0))
        {
            if (autoCapsInjected && vk >= (uint)Keys.A && vk <= (uint)Keys.Z)
            {
                SendUnicodeString(((char)vk).ToString());
                _swallowedKeyUps.Add(vk);
                return (IntPtr)(-1);
            }

            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        int bs = res.BackspaceCount;
        bool useShiftLeft = false;
        string prefixText = "";
        if (_config.FixRecommendBrowser && res.ExtCode != 4 && res.Code == NativeEngine.CodeWillProcess && bs > 0)
        {
            if (ChromiumExes.Contains(exe))
            {
                useShiftLeft = true;
                if (bs == 1) bs--;
            }
            else if (FirefoxExes.Contains(exe))
            {
                prefixText = "\u202F";
                bs++;
            }
        }

        string text = prefixText + res.GetText();
        SendCombinedInputs(useShiftLeft, bs, text, res.AppendControlVk);

        _swallowedKeyUps.Add(vk);
        return (IntPtr)(-1);
    }

    private void PostLdClipboardPaste()
    {
        _uiSync.Post(_ =>
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText();
                    if (!string.IsNullOrEmpty(text))
                    {
                        _ldConn.SendCommit(0, text.Replace("\r\n", "\n"));
                        return;
                    }
                }
                _ldConn.SendKey(ANDROID_KEYCODE_PASTE);
            }
            catch { }
        }, null);
    }

    private static bool IsCjkImeOpenFast(IntPtr fg)
    {
        uint tid = GetWindowThreadProcessId(fg, out _);
        if (tid == 0) return false;
        ushort langId = (ushort)((ulong)GetKeyboardLayout(tid) & 0xFFFF);
        // Only Japanese (0x0411), Korean (0x0412), Chinese (0x0404/0x0804/0x0C04/0x1004/0x1404) use CJK IME
        if (langId is not (0x0411 or 0x0412 or 0x0404 or 0x0804 or 0x0C04 or 0x1004 or 0x1404))
        {
            return false;
        }
        IntPtr hIme = ImmGetDefaultIMEWnd(fg);
        if (hIme == IntPtr.Zero) return false;
        IntPtr ok = SendMessageTimeout(hIme, WM_IME_CONTROL, (IntPtr)IMC_GETOPENSTATUS, IntPtr.Zero,
            SMTO_ABORTIFHUNG | SMTO_BLOCK, 10, out IntPtr result);
        return ok != IntPtr.Zero && result != IntPtr.Zero;
    }

    private void SendCombinedInputs(bool useShiftLeft, int backspaces, string? text, int appendControlVk)
    {
        int bsCount = (backspaces > 0 && backspaces < 64) ? backspaces : 0;
        int textLen = text?.Length ?? 0;
        int total = (useShiftLeft ? 4 : 0) + (bsCount * 2) + (textLen * 2) + (appendControlVk != 0 ? 2 : 0);
        if (total == 0) return;

        var inputs = new INPUT[total];
        int idx = 0;

        if (useShiftLeft)
        {
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_LSHIFT, dwFlags = 0, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = (ushort)Keys.Left, dwFlags = KEYEVENTF_EXTENDEDKEY, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = (ushort)Keys.Left, dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_LSHIFT, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = (IntPtr)1 } };
        }

        for (int i = 0; i < bsCount; i++)
        {
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_BACK, dwFlags = 0, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_BACK, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = (IntPtr)1 } };
        }

        for (int i = 0; i < textLen; i++)
        {
            ushort ch = text![i];
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, dwExtraInfo = (IntPtr)1 } };
        }

        if (appendControlVk != 0)
        {
            ushort vk = (ushort)appendControlVk;
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = vk, dwFlags = 0, dwExtraInfo = (IntPtr)1 } };
            inputs[idx++] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = (IntPtr)1 } };
        }

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != (uint)inputs.Length)
        {
            QueueDiag($"SendInput mismatch sent={sent}/{inputs.Length}");
        }
    }

    private void QueueDiag(string msg)
    {
        if (_diagQueue.Count > 64) return;
        _diagQueue.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {msg}");
        long now = Environment.TickCount64;
        if (now - _lastDiagFlushTick > 3000)
        {
            _lastDiagFlushTick = now;
            _ = Task.Run(() =>
            {
                try
                {
                    var sb = new StringBuilder();
                    while (_diagQueue.TryDequeue(out var line)) sb.AppendLine(line);
                    if (sb.Length > 0)
                    {
                        Directory.CreateDirectory(AppConfig.AppDataDir);
                        File.AppendAllText(DiagLogPath, sb.ToString());
                    }
                }
                catch { }
            });
        }
    }

    private void SendBackspaces(int count) =>
        SendCombinedInputs(false, count, null, 0);

    private void SendUnicodeString(string text) =>
        SendCombinedInputs(false, 0, text, 0);

    public void Dispose()
    {
        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThread?.Join(500);
            _hookThreadId = 0;
        }
    }
}
