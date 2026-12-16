using System;
using System.Collections.Generic;
using System.Text;
using OpenKeyStudio.Services;

internal static class Program
{
    private static readonly Dictionary<char, ushort> CharToVk = new()
    {
        [' '] = 0x20, [','] = 0xBC, ['.'] = 0xBE
    };

    private static string SimulateOpenKey(string keys)
    {
        NativeEngine.ok_reset_session();
        var buf = new StringBuilder();
        foreach (char c in keys)
        {
            ushort vk;
            byte caps = 0;
            if (c >= 'a' && c <= 'z') vk = (ushort)(0x41 + (c - 'a'));
            else if (c >= 'A' && c <= 'Z') { vk = (ushort)(0x41 + (c - 'A')); caps = 1; }
            else if (c >= '0' && c <= '9') vk = (ushort)(0x30 + (c - '0'));
            else if (CharToVk.TryGetValue(c, out var v)) vk = v;
            else continue;

            NativeEngine.ok_handle_key(vk, caps, 0, caps, out var res);
            if (res.Code == NativeEngine.CodeDoNothing)
            {
                buf.Append(c);
            }
            else
            {
                int bs = res.BackspaceCount;
                if (bs > 0 && buf.Length >= bs) buf.Length -= bs;
                buf.Append(res.GetText());
            }
        }
        return buf.ToString();
    }

    private static int Main()
    {
        NativeEngine.ok_init();
        var cfg = new NativeEngine.OkConfig
        {
            Language = 1, InputType = 0, CodeTable = 0,
            CheckSpelling = 1, UseModernOrthography = 1, RestoreIfWrongSpelling = 1,
            UseMacro = 1, UseMacroInEnglishMode = 1, AutoCapsMacro = 0
        };
        NativeEngine.ok_set_config(ref cfg);
        NativeEngine.ok_macro_add("dc", "được");
        NativeEngine.ok_macro_add("hcm", "TP.HCM");

        var tests = new (string input, string expected)[]
        {
            ("lamf ", "làm "),
            ("vaof ", "vào "),
            ("vaayj ", "vậy "),
            ("truongwf ", "trường "),
            ("nguoiwf ", "người "),
            ("dduowcj ", "được "),
            ("Dduowcj ", "Được "),
            ("e cho a lamf quen nha ", "e cho a làm quen nha "),
            ("messsenger ", "messenger "),
            ("telex ", "telex "),
            ("dc ", "được "),
            ("hcm ", "TP.HCM "),
            ("tuwj nhieen bij lag gox phims bij sai lieen tucj ", "tự nhiên bị lag gõ phím bị sai liên tục "),
            ("gif bij thif vif ", "gì bị thì vì "),
        };

        int fails = 0;
        foreach (var (inp, exp) in tests)
        {
            string act = SimulateOpenKey(inp);
            if (act != exp)
            {
                Console.WriteLine($"FAIL: '{inp}' -> '{act}' (expected '{exp}')");
                fails++;
            }
            else
            {
                Console.WriteLine($"PASS: '{inp}' -> '{act}'");
            }
        }

        // Verify macro always works even in English mode (Language = 0) and keeps exact casing
        cfg.Language = 0;
        NativeEngine.ok_set_config(ref cfg);
        string enMacroAct = SimulateOpenKey("hcm ");
        if (enMacroAct != "TP.HCM ")
        {
            Console.WriteLine($"FAIL (EN macro): 'hcm ' -> '{enMacroAct}' (expected 'TP.HCM ')");
            fails++;
        }
        else
        {
            Console.WriteLine($"PASS (EN macro): 'hcm ' -> '{enMacroAct}'");
        }

        return fails == 0 ? 0 : 1;
    }
}
