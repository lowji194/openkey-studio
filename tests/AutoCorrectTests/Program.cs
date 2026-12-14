using System;
using System.Text;
using OpenKeyStudio.Services;

Console.OutputEncoding = Encoding.UTF8;

int passed = 0;
int failed = 0;

void AssertFix(string input, string? expected, string label)
{
    string? actual = VietnameseAutoCorrect.TryFixWord(input);
    if (string.Equals(actual, expected, StringComparison.Ordinal))
    {
        Console.WriteLine($"[PASS] {label}: '{input}' -> '{actual ?? "null"}'");
        passed++;
    }
    else
    {
        Console.WriteLine($"[FAIL] {label}: '{input}' -> expected '{expected ?? "null"}', actual '{actual ?? "null"}'");
        failed++;
    }
}

// 1. Misplaced tones
AssertFix("trưòng", "trường", "Misplaced tone trường");
AssertFix("ngưòi", "người", "Misplaced tone người");
AssertFix("đưọc", "được", "Misplaced tone được");
AssertFix("qủa", "quả", "Misplaced tone quả");
AssertFix("bủôi", "buổi", "Misplaced tone buổi");

// 2. Transpositions
AssertFix("khôgn", "không", "Transposition không");
AssertFix("khoogn", "không", "Restored typo khoogn -> không");
AssertFix("cugnx", "cũng", "Transposition cũng");
AssertFix("đagn", "đang", "Transposition đang");
AssertFix("thàhn", "thành", "Transposition thành");
AssertFix("thahfn", "thành", "Telex transposition thahfn -> thành");
AssertFix("nhữgn", "những", "Transposition những");
AssertFix("nhưgnx", "những", "Telex transposition nhưgnx -> những");
AssertFix("vệit", "việt", "Transposition việt");
AssertFix("viêjt", "việt", "Telex transposition viêjt -> việt");
AssertFix("mihfn", "mình", "Telex transposition mihfn -> mình");
AssertFix("trươnfg", "trường", "Telex transposition trươnfg -> trường");
AssertFix("ngươif", "người", "Telex transposition ngươif -> người");
AssertFix("đươcj", "được", "Telex transposition đươcj -> được");

AssertFix("lắgn", "lắng", "Dict transposition lắng");
AssertFix("làmm", "làm", "Duplicate tap làm");
AssertFix("khôngg", "không", "Duplicate tap không");
AssertFix("đượcc", "được", "Duplicate tap được");
AssertFix("rồii", "rồi", "Duplicate tap rồi");
AssertFix("khômg", "không", "QWERTY neighbor khômg -> không");
AssertFix("thàmh", "thành", "QWERTY neighbor thàmh -> thành");
AssertFix("đúmg", "đúng", "QWERTY neighbor đúmg -> đúng");
AssertFix("hứơng", "hướng", "Dict + tone normalize hướng");
AssertFix("xừơng", "xưởng", "Dict + tone normalize xưởng");
AssertFix("ngàoy", "ngày", "Neighbor drop ngày");
AssertFix("tạoi", "tại", "Neighbor drop tại");

// 3. Casing preservation
AssertFix("Khôgn", "Không", "TitleCase Khôgn");
AssertFix("KHÔGN", "KHÔNG", "UpperCase KHÔGN");
AssertFix("Trưòng", "Trường", "TitleCase Trưòng");
AssertFix("NGƯÒI", "NGƯỜI", "UpperCase NGƯÒI");

// 4. Negative cases (must NOT corrupt valid words, English, or chat abbreviations)
AssertFix("làm", null, "Valid syllable làm");
AssertFix("dược", null, "Valid syllable dược");
AssertFix("thủy", null, "Valid old-style thủy");
AssertFix("thuỷ", null, "Valid modern-style thuỷ");
AssertFix("hòa", null, "Valid old-style hòa");
AssertFix("hoà", null, "Valid modern-style hoà");
AssertFix("hello", null, "English word hello");
AssertFix("working", null, "English word working");
AssertFix("ko", null, "Chat abbr ko");
AssertFix("dc", null, "Chat abbr dc");
AssertFix("rùi", null, "Chat word rùi");

Console.WriteLine($"Total: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
