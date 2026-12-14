using System;
using System.Text;
using LdVnBridge;

internal static class TestRunner
{
    private static string SimulateTyping(string input)
    {
        var engine = new TelexEngine();
        var buf = new StringBuilder();
        foreach (char c in input)
        {
            if (c == '<') // Backspace token
            {
                var (handled, del, text) = engine.ProcessBackspace();
                if (handled)
                {
                    if (del > 0 && buf.Length >= del) buf.Length -= del;
                    buf.Append(text);
                }
                else if (buf.Length > 0)
                {
                    buf.Length -= 1;
                }
            }
            else
            {
                var (del, text) = engine.ProcessChar(c);
                if (del > 0 && buf.Length >= del) buf.Length -= del;
                buf.Append(text);
            }
        }
        return buf.ToString();
    }

    private static int Main()
    {
        var cases = new (string input, string expected)[]
        {
            ("lamf", "làm"),
            ("lafm", "làm"),
            ("vaof", "vào"),
            ("vafo", "vào"),
            ("vaayj", "vậy"),
            ("vaajy", "vậy"),
            ("chao", "chao"),
            ("chaof", "chào"),
            ("ruif", "rùi"),
            ("nef", "nè"),
            ("chucs e buooir toois toots lanhf nha", "chúc e buổi tối tốt lành nha"),
            ("e cho a lamf quen nha a owr tuwf sown bawcs ninh khoong bieets e owr ddaau vaayj ddos",
             "e cho a làm quen nha a ở từ sơn bắc ninh không biết e ở đâu vậy đó"),
            ("truongwf", "trường"),
            ("truowngf", "trường"),
            ("nguoiwf", "người"),
            ("dduowcj", "được"),
            ("dduocwj", "được"),
            ("ddc", "đc"),
            ("quaf", "quà"),
            ("giaf", "già"),
            ("gif", "gì"),
            ("thuyr", "thuỷ"),
            ("hoaf", "hoà"),
            ("toanf", "toàn"),
            ("tieenf", "tiền"),
            ("chuyeenf", "chuyền"),
            ("hieeur", "hiểu"),
            ("LAMF VAJ", "LÀM VẠ"),
            ("VAAYJ", "VẬY"),
            ("DDi", "Đi"),
            ("aaa", "aa"),
            ("ddd", "dd"),
            ("lamff", "lamf"),
            ("lamfz", "lam"),
            ("telex", "telex"),
            ("messenger", "messenger"),
            ("facebook", "facebook"),
            ("window", "window"),
            ("mama", "mama"),
            ("lamf<m", "làm"),
            ("lamf<<afm", "làm"),
        };

        int failed = 0;
        foreach (var (input, expected) in cases)
        {
            string actual = SimulateTyping(input);
            if (actual != expected)
            {
                Console.WriteLine($"FAIL: '{input}' -> '{actual}' (expected '{expected}')");
                failed++;
            }
            else
            {
                Console.WriteLine($"PASS: '{input}' -> '{actual}'");
            }
        }

        Console.WriteLine($"\nSummary: {cases.Length - failed}/{cases.Length} passed.");
        return failed == 0 ? 0 : 1;
    }
}
