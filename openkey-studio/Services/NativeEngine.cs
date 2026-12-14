using System;
using System.Runtime.InteropServices;

namespace OpenKeyStudio.Services;

public static class NativeEngine
{
    private const string DllName = "OpenKeyEngine.dll";
    public static readonly object SyncLock = new();

    public const int CodeDoNothing = 0;
    public const int CodeWillProcess = 1;
    public const int CodeBreakWord = 2;
    public const int CodeRestore = 3;
    public const int CodeReplaceMacro = 4;
    public const int CodeRestoreAndStartNewSession = 5;

    [StructLayout(LayoutKind.Sequential)]
    public struct OkConfig
    {
        public int Language;
        public int InputType;
        public int CodeTable;
        public int FreeMark;
        public int CheckSpelling;
        public int UseModernOrthography;
        public int QuickTelex;
        public int RestoreIfWrongSpelling;
        public int UseMacro;
        public int UseMacroInEnglishMode;
        public int AutoCapsMacro;
        public int UpperCaseFirstChar;
        public int AllowConsonantZFWJ;
        public int QuickStartConsonant;
        public int QuickEndConsonant;
        public int TempOffSpelling;
        public int TempOffOpenKey;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OkResult
    {
        public int Code;
        public int BackspaceCount;
        public int ExtCode;
        public int AppendControlVk;
        public int Utf16Len;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public ushort[] Utf16Text;

        public string GetText()
        {
            if (Utf16Len <= 0 || Utf16Text == null) return "";
            int n = Math.Min(Utf16Len, Utf16Text.Length);
            var chars = new char[n];
            for (int i = 0; i < n; i++) chars[i] = (char)Utf16Text[i];
            return new string(chars);
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_init();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_set_config(ref OkConfig cfg);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_get_config(out OkConfig cfg);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_reset_session();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_mouse_down();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_temp_off_spelling();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_temp_off_engine(int off);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_handle_key(
        ushort vkCode,
        byte capsStatus,
        int otherControlKey,
        int shiftPressed,
        out OkResult outResult);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ok_macro_add(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string content);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ok_macro_delete(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_macro_clear();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_macro_load_file(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int append);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ok_macro_save_file(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
}
