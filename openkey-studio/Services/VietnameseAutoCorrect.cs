using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenKeyStudio.Services;

/// <summary>
/// Laban Key-style Vietnamese spelling & typo autocorrect backed by the full 6,605-syllable
/// standard Vietnamese dictionary (plus old/modern orthography variants), QWERTY key-adjacency
/// substitution, duplicate-tap cleanup, adjacent transposition, and tone normalization.
/// Zero false-positives on valid English words or casual chat abbreviations.
/// </summary>
public static class VietnameseAutoCorrect
{
    // Safe explicit typo dictionary: catches Telex slips before Unicode diacritics form
    // (or after OpenKey's restore) without touching valid English words or chat abbrs.
    private static readonly Dictionary<string, string> ExactFixes = new(StringComparer.OrdinalIgnoreCase)
    {
        // High-frequency fast-typing / Telex transposition slips
        ["khôgn"] = "không", ["khoogn"] = "không", ["khôg"] = "không", ["kôhng"] = "không",
        ["cugnx"] = "cũng",  ["cũgn"] = "cũng",  ["cuxgn"] = "cũng",  ["cuxng"] = "cũng",
        ["đagn"] = "đang",   ["đag"] = "đang",   ["ddag"] = "đang",   ["ddagn"] = "đang",
        ["đươc"] = "được",   ["đưọc"] = "được",  ["đựoc"] = "được",  ["đưcọ"] = "được",
        ["đcưo"] = "được",   ["đươcj"] = "được", ["đươjc"] = "được", ["duocj"] = "được",
        ["dduocj"] = "được", ["dduowcj"] = "được",
        ["trưòng"] = "trường", ["trừơng"] = "trường", ["trươnfg"] = "trường", ["trưongf"] = "trường",
        ["trưcớ"] = "trước",   ["trưóc"] = "trước",   ["trừơc"] = "trước",   ["trươcs"] = "trước",
        ["ngưòi"] = "người",   ["ngừơi"] = "người",   ["ngưoi"] = "người",   ["ngươif"] = "người",
        ["nguoiwf"] = "người", ["nguwowif"] = "người",
        ["nứơc"] = "nước",     ["nưóc"] = "nước",     ["nươcs"] = "nước",    ["nuowcs"] = "nước",
        ["mừơi"] = "mười",     ["mưòi"] = "mười",     ["mươif"] = "mười",
        ["cừơi"] = "cười",     ["cưòi"] = "cười",     ["cươif"] = "cười",
        ["từơi"] = "tươi",     ["tưọi"] = "tươi",     ["tươif"] = "tươi",
        ["bủôi"] = "buổi",     ["buôi"] = "buổi",     ["buôir"] = "buổi",
        ["tìên"] = "tiền",     ["tíên"] = "tiến",     ["tiêns"] = "tiến",    ["tiefn"] = "tiền",
        ["tiếgn"] = "tiếng",   ["tiêgns"] = "tiếng",
        ["chìêu"] = "chiều",   ["chíêu"] = "chiếu",
        ["hòan"] = "hoàn",     ["hoafn"] = "hoàn",    ["tòan"] = "toàn",     ["toafn"] = "toàn",
        ["thàhn"] = "thành",   ["thahfn"] = "thành",  ["thanfh"] = "thành",
        ["nhữgn"] = "những",   ["nhưgnx"] = "những",  ["nhuwgnx"] = "những",
        ["chúgn"] = "chúng",   ["chugns"] = "chúng",
        ["giốgn"] = "giống",   ["giôgns"] = "giống",
        ["đúgn"] = "đúng",     ["đugns"] = "đúng",    ["ddugns"] = "đúng",
        ["tưởgn"] = "tưởng",   ["tưỏng"] = "tưởng",
        ["vệit"] = "việt",     ["viêtj"] = "việt",    ["viêjt"] = "việt",    ["vieejt"] = "việt",
        ["mìhn"] = "mình",     ["mihfn"] = "mình",    ["minhf"] = "mình",
        ["lmaf"] = "làm",      ["laamf"] = "làm",     ["laà"] = "làm",
        ["vầo"] = "vào",       ["vaofo"] = "vào",     ["vàoi"] = "vào",
        ["vậyi"] = "vậy",      ["vâậ"] = "vậy",      ["vaayj"] = "vậy",
        ["qủa"] = "quả",       ["qúa"] = "quá",       ["gìa"] = "già",       ["gía"] = "giá",
        ["tạoi"] = "tại",      ["ngàoy"] = "ngày",    ["nàoy"] = "này",      ["nàuy"] = "này",
        ["ngàuy"] = "ngày",    ["saao"] = "sao",      ["roiof"] = "rồi",     ["rồii"] = "rồi",
        ["giừơng"] = "giường", ["từơng"] = "tường",   ["đừơng"] = "đường",   ["lừơi"] = "lười",
        ["sừơn"] = "sườn",     ["vừơn"] = "vườn",     ["hứơng"] = "hướng",   ["xừơng"] = "xưởng",
        ["phừơng"] = "phường", ["thừơng"] = "thường", ["lừơng"] = "lường",   ["dừơng"] = "dường",
        ["chừơng"] = "chường", ["chứơng"] = "chướng", ["thứơc"] = "thước",   ["bứơc"] = "bước",
        ["lứơt"] = "lướt",     ["mứơt"] = "mướt",     ["vứơng"] = "vướng",   ["sứơng"] = "sướng",
        ["nứơng"] = "nướng",   ["gừơm"] = "gươm",     ["bừơm"] = "bướm",    ["chừơm"] = "chườm",
        ["hừơu"] = "hươu",     ["rừơu"] = "rượu",
        ["chuwsa"] = "chưa",   ["chưaa"] = "chưa",    ["cungx"] = "cũng",
        ["dduoc"] = "được",    ["hoacj"] = "hoặc",    ["giupf"] = "giúp",    ["xemj"] = "xem",
        ["nhieuf"] = "nhiều",  ["nhièu"] = "nhiều",   ["ngheee"] = "nghe",   ["bieets"] = "biết",
        ["muoosn"] = "muốn",   ["xuoongs"] = "xuống", ["thichs"] = "thích",
    };

    private static readonly HashSet<string> ChatWhitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        "ko", "k", "dc", "đc", "dk", "đk", "rùi", "z", "hok", "bik", "iu",
        "uh", "uk", "ok", "àk", "ak", "nha", "nhe", "j", "vs", "ntn", "kb", "ib", "sp", "ad"
    };

    // QWERTY keyboard horizontal & diagonal neighbor map for accidental key-slip fixes
    private static readonly Dictionary<char, string> QwertyNeighbors = new()
    {
        ['q'] = "wa",     ['w'] = "qeas",   ['e'] = "wrsd",   ['r'] = "etdf",   ['t'] = "ryfg",
        ['y'] = "tugh",   ['u'] = "yihj",   ['i'] = "uojk",   ['o'] = "iplk",   ['p'] = "ol",
        ['a'] = "qwsz",   ['s'] = "wedxza", ['d'] = "erfcxs", ['f'] = "rtgvcd", ['g'] = "tyhbvf",
        ['h'] = "yujnbg", ['j'] = "uikmnh", ['k'] = "iolmj",  ['l'] = "opk",
        ['z'] = "asx",    ['x'] = "zsdc",   ['c'] = "xdfv",   ['v'] = "cfgb",   ['b'] = "vghn",
        ['n'] = "bhjm",   ['m'] = "njk"
    };

    private static readonly Dictionary<char, (char baseVowel, char mod, int tone)> CharToParts = new()
    {
        ['a'] = ('a', '\0', 0), ['á'] = ('a', '\0', 1), ['à'] = ('a', '\0', 2), ['ả'] = ('a', '\0', 3), ['ã'] = ('a', '\0', 4), ['ạ'] = ('a', '\0', 5),
        ['â'] = ('a', 'a', 0),  ['ấ'] = ('a', 'a', 1),  ['ầ'] = ('a', 'a', 2),  ['ẩ'] = ('a', 'a', 3),  ['ẫ'] = ('a', 'a', 4),  ['ậ'] = ('a', 'a', 5),
        ['ă'] = ('a', 'w', 0),  ['ắ'] = ('a', 'w', 1),  ['ằ'] = ('a', 'w', 2),  ['ẳ'] = ('a', 'w', 3),  ['ẵ'] = ('a', 'w', 4),  ['ặ'] = ('a', 'w', 5),
        ['e'] = ('e', '\0', 0), ['é'] = ('e', '\0', 1), ['è'] = ('e', '\0', 2), ['ẻ'] = ('e', '\0', 3), ['ẽ'] = ('e', '\0', 4), ['ẹ'] = ('e', '\0', 5),
        ['ê'] = ('e', 'e', 0),  ['ế'] = ('e', 'e', 1),  ['ề'] = ('e', 'e', 2),  ['ể'] = ('e', 'e', 3),  ['ễ'] = ('e', 'e', 4),  ['ệ'] = ('e', 'e', 5),
        ['i'] = ('i', '\0', 0), ['í'] = ('i', '\0', 1), ['ì'] = ('i', '\0', 2), ['ỉ'] = ('i', '\0', 3), ['ĩ'] = ('i', '\0', 4), ['ị'] = ('i', '\0', 5),
        ['o'] = ('o', '\0', 0), ['ó'] = ('o', '\0', 1), ['ò'] = ('o', '\0', 2), ['ỏ'] = ('o', '\0', 3), ['õ'] = ('o', '\0', 4), ['ọ'] = ('o', '\0', 5),
        ['ô'] = ('o', 'o', 0),  ['ố'] = ('o', 'o', 1),  ['ồ'] = ('o', 'o', 2),  ['ổ'] = ('o', 'o', 3),  ['ỗ'] = ('o', 'o', 4),  ['ộ'] = ('o', 'o', 5),
        ['ơ'] = ('o', 'w', 0),  ['ớ'] = ('o', 'w', 1),  ['ờ'] = ('o', 'w', 2),  ['ở'] = ('o', 'w', 3),  ['ỡ'] = ('o', 'w', 4),  ['ợ'] = ('o', 'w', 5),
        ['u'] = ('u', '\0', 0), ['ú'] = ('u', '\0', 1), ['ù'] = ('u', '\0', 2), ['ủ'] = ('u', '\0', 3), ['ũ'] = ('u', '\0', 4), ['ụ'] = ('u', '\0', 5),
        ['ư'] = ('u', 'w', 0),  ['ứ'] = ('u', 'w', 1),  ['ừ'] = ('u', 'w', 2),  ['ử'] = ('u', 'w', 3),  ['ữ'] = ('u', 'w', 4),  ['ự'] = ('u', 'w', 5),
        ['y'] = ('y', '\0', 0), ['ý'] = ('y', '\0', 1), ['ỳ'] = ('y', '\0', 2), ['ỷ'] = ('y', '\0', 3), ['ỹ'] = ('y', '\0', 4), ['ỵ'] = ('y', '\0', 5),
    };

    private static readonly Dictionary<(char baseVowel, char mod, int tone), char> PartsToChar = BuildPartsToChar();

    private static readonly HashSet<string> ValidOnsets = new(StringComparer.Ordinal)
    {
        "", "b", "c", "ch", "d", "đ", "g", "gh", "gi", "h", "k", "kh",
        "l", "m", "n", "ng", "ngh", "nh", "p", "ph", "qu", "r", "s",
        "t", "th", "tr", "v", "x"
    };

    private static readonly HashSet<string> ValidCodas = new(StringComparer.Ordinal)
    {
        "", "c", "ch", "m", "n", "ng", "nh", "p", "t"
    };

    private static readonly HashSet<string> ValidPlainNuclei = new(StringComparer.Ordinal)
    {
        "a", "ai", "ao", "au", "ay",
        "ă", "â", "âu", "ây",
        "e", "eo", "ê", "êu",
        "i", "ia", "iê", "iêu", "iu",
        "o", "oa", "oai", "oao", "oay", "oă", "oe", "oeo", "oi",
        "ô", "ôi", "ơ", "ơi",
        "u", "ua", "uă", "uâ", "uây", "uê", "ui", "uô", "uôi", "uơ", "uy", "uya", "uyê", "uyu",
        "ư", "ưa", "ưi", "ươ", "ươi", "ươu", "ưu",
        "y", "yê", "yêu"
    };

    private static readonly HashSet<string> DictSyllables = LoadDictionarySyllables();

    private static Dictionary<(char, char, int), char> BuildPartsToChar()
    {
        var d = new Dictionary<(char, char, int), char>();
        foreach (var kv in CharToParts)
        {
            d[kv.Value] = kv.Key;
        }
        return d;
    }

    private static HashSet<string> LoadDictionarySyllables()
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { "đc", "đk" };
        var asm = typeof(VietnameseAutoCorrect).Assembly;
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("vi_syllables.txt", StringComparison.OrdinalIgnoreCase));
        if (resName != null)
        {
            using Stream? s = asm.GetManifestResourceStream(resName);
            if (s != null)
            {
                using var reader = new StreamReader(s, Encoding.UTF8);
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    string syl = line.Trim();
                    if (syl.Length == 0) continue;
                    set.Add(syl);

                    // Also accept traditional orthography variants (oà <-> òa, oè <-> òe, uỳ <-> ùy)
                    string? alt = ToggleOldModernVariant(syl);
                    if (alt != null) set.Add(alt);
                }
            }
        }
        return set;
    }

    private static string? ToggleOldModernVariant(string syl)
    {
        // Map modern trailing-tone oa/oe/uy -> old leading-tone (e.g. hoà -> hòa, thuỷ -> thủy)
        if (syl.Length < 2) return null;
        string tail2 = syl.Substring(syl.Length - 2);
        if (!CharToParts.TryGetValue(tail2[0], out var p0) || !CharToParts.TryGetValue(tail2[1], out var p1))
            return null;
        if (p0.tone != 0 || p1.tone == 0 || p0.mod != '\0' || p1.mod != '\0')
            return null;

        bool isPair = (p0.baseVowel == 'o' && p1.baseVowel is 'a' or 'e')
                   || (p0.baseVowel == 'u' && p1.baseVowel == 'y');
        if (!isPair) return null;

        if (PartsToChar.TryGetValue((p0.baseVowel, '\0', p1.tone), out char c0) &&
            PartsToChar.TryGetValue((p1.baseVowel, '\0', 0), out char c1))
        {
            return string.Concat(syl.AsSpan(0, syl.Length - 2), c0.ToString(), c1.ToString());
        }
        return null;
    }

    public static bool HasVietnameseDiacritic(string word)
    {
        foreach (char c in word)
        {
            char lc = char.ToLowerInvariant(c);
            if (lc == 'đ') return true;
            if (CharToParts.TryGetValue(lc, out var p) && (p.mod != '\0' || p.tone != 0))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsValidVietnameseSyllable(string word)
    {
        if (string.IsNullOrEmpty(word)) return false;
        string lower = word.ToLowerInvariant();
        if (DictSyllables.Count > 10 && DictSyllables.Contains(lower)) return true;
        return IsStructurallyValidSyllable(lower);
    }

    private static bool IsStructurallyValidSyllable(string lower)
    {
        if (lower is "đc" or "đk") return true;

        int i = 0;
        string onset;
        if (lower.StartsWith("qu") && lower.Length > 2 && IsVowelChar(lower[2]))
        {
            onset = "qu";
            i = 2;
        }
        else if (lower.StartsWith("gi") && lower.Length > 2 && IsVowelChar(lower[2]))
        {
            onset = "gi";
            i = 2;
        }
        else
        {
            int start = i;
            while (i < lower.Length && !IsVowelChar(lower[i])) i++;
            onset = lower.Substring(start, i - start);
        }

        if (!ValidOnsets.Contains(onset)) return false;

        int vStart = i;
        while (i < lower.Length && IsVowelChar(lower[i])) i++;
        if (i == vStart) return false;
        string vowelSpan = lower.Substring(vStart, i - vStart);
        string coda = lower.Substring(i);

        if (!ValidCodas.Contains(coda)) return false;

        int toneCount = 0;
        var plainSb = new StringBuilder(vowelSpan.Length);
        foreach (char vc in vowelSpan)
        {
            if (!CharToParts.TryGetValue(vc, out var parts)) return false;
            if (parts.tone != 0) toneCount++;
            if (PartsToChar.TryGetValue((parts.baseVowel, parts.mod, 0), out char plain))
            {
                plainSb.Append(plain);
            }
        }
        if (toneCount > 1) return false;

        string plainNucleus = plainSb.ToString();
        if (!ValidPlainNuclei.Contains(plainNucleus)) return false;

        if (toneCount == 1 && vowelSpan.Length >= 2)
        {
            int toneIdx = -1;
            for (int k = 0; k < vowelSpan.Length; k++)
            {
                if (CharToParts[vowelSpan[k]].tone != 0) toneIdx = k;
            }
            if (plainNucleus is "ươ" or "iê" or "yê" or "uô" && toneIdx != 1) return false;
            if (plainNucleus is "oa" or "oe" or "uy" && !string.IsNullOrEmpty(coda) && toneIdx != 1) return false;
            if (plainNucleus is "uơ" && !string.IsNullOrEmpty(coda)) return false;
            if (toneIdx == 0 && plainNucleus.Length == 2 && CharToParts[vowelSpan[1]].mod != '\0') return false;
        }

        if (toneCount == 1 && coda is "c" or "ch" or "p" or "t")
        {
            int tone = 0;
            foreach (char vc in vowelSpan)
            {
                int t = CharToParts[vc].tone;
                if (t != 0) tone = t;
            }
            if (tone is not (1 or 5)) return false;
        }

        return true;
    }

    private static bool IsKnownDictionarySyllable(string lower)
    {
        if (DictSyllables.Count > 10)
        {
            return DictSyllables.Contains(lower);
        }
        return IsStructurallyValidSyllable(lower);
    }

    /// <summary>
    /// Laban Key-style spelling fixer: repairs invalid Vietnamese words using the embedded
    /// 6,605-syllable dictionary, exact Telex typo map, duplicate-tap removal, adjacent
    /// transposition, and QWERTY neighbor correction without corrupting English or chat words.
    /// </summary>
    public static string? TryFixWord(string word)
    {
        if (string.IsNullOrEmpty(word) || word.Length < 2 || word.Length > 10) return null;
        if (ChatWhitelist.Contains(word)) return null;

        // 1. Explicit Telex typo map (catches slips before diacritics form, e.g. "cugnx", "khoogn", "thahfn")
        if (ExactFixes.TryGetValue(word, out string? fixedExact))
        {
            return MatchCasing(word, fixedExact);
        }

        // Everything below requires at least one Vietnamese diacritic so English words remain untouched
        if (!HasVietnameseDiacritic(word)) return null;
        string lower = word.ToLowerInvariant();
        if (IsKnownDictionarySyllable(lower) || IsStructurallyValidSyllable(lower)) return null;

        // 2. Tone & 'ươ' horn normalization on invalid Vietnamese vowel clusters (e.g. "trưòng", "nứơc", "qủa")
        string? toneFixed = TryNormalizeTonePlacement(lower);
        if (toneFixed != null && IsKnownDictionarySyllable(toneFixed))
        {
            return MatchCasing(word, toneFixed);
        }

        // 3. Duplicate double-tap deletion (e.g. "làmm" -> "làm", "khôngg" -> "không", "rồii" -> "rồi")
        for (int i = 0; i < lower.Length - 1; i++)
        {
            if (lower[i] == lower[i + 1])
            {
                string cand = lower.Remove(i + 1, 1);
                cand = TryNormalizeTonePlacement(cand) ?? cand;
                if (IsKnownDictionarySyllable(cand))
                {
                    return MatchCasing(word, cand);
                }
            }
        }

        // 4. Single adjacent character transposition (e.g. "khôgn" -> "không", "lắgn" -> "lắng", "mìhn" -> "mình")
        string? uniqueTranspose = FindUniqueMatch(GenerateAdjacentTranspositions(lower));
        if (uniqueTranspose != null)
        {
            return MatchCasing(word, uniqueTranspose);
        }

        // 5. Extra adjacent QWERTY key deletion (e.g. "ngàoy" -> "ngày", "tạoi" -> "tại", "vàoi" -> "vào")
        if (lower.Length >= 4)
        {
            string? uniqueDrop = FindUniqueMatch(GenerateNeighborKeyDrops(lower));
            if (uniqueDrop != null)
            {
                return MatchCasing(word, uniqueDrop);
            }
        }

        // 6. Single QWERTY neighbor substitution (e.g. "khômg" -> "không", "thàmh" -> "thành", "đúmg" -> "đúng")
        if (lower.Length >= 3)
        {
            string? uniqueSub = FindUniqueMatch(GenerateQwertyNeighborSubs(lower));
            if (uniqueSub != null)
            {
                return MatchCasing(word, uniqueSub);
            }
        }

        return null;
    }

    private static string? FindUniqueMatch(IEnumerable<string> candidates)
    {
        string? found = null;
        foreach (string raw in candidates)
        {
            string cand = TryNormalizeTonePlacement(raw) ?? raw;
            if (!IsKnownDictionarySyllable(cand)) continue;
            if (found != null && found != cand) return null; // ambiguous
            found = cand;
        }
        return found;
    }

    private static IEnumerable<string> GenerateAdjacentTranspositions(string lower)
    {
        for (int i = 0; i < lower.Length - 1; i++)
        {
            if (lower[i] == lower[i + 1]) continue;
            char[] arr = lower.ToCharArray();
            (arr[i], arr[i + 1]) = (arr[i + 1], arr[i]);
            yield return new string(arr);
        }
    }

    private static IEnumerable<string> GenerateNeighborKeyDrops(string lower)
    {
        for (int i = 0; i < lower.Length; i++)
        {
            char baseCh = GetBaseAscii(lower[i]);
            bool adjLeft = i > 0 && IsQwertyAdjacent(baseCh, GetBaseAscii(lower[i - 1]));
            bool adjRight = i + 1 < lower.Length && IsQwertyAdjacent(baseCh, GetBaseAscii(lower[i + 1]));
            if (adjLeft || adjRight)
            {
                yield return lower.Remove(i, 1);
            }
        }
    }

    private static IEnumerable<string> GenerateQwertyNeighborSubs(string lower)
    {
        for (int i = 0; i < lower.Length; i++)
        {
            char ch = lower[i];
            if (!QwertyNeighbors.TryGetValue(ch, out string? neighbors)) continue;
            char[] arr = lower.ToCharArray();
            foreach (char nb in neighbors)
            {
                arr[i] = nb;
                yield return new string(arr);
            }
        }
    }

    private static char GetBaseAscii(char c)
    {
        if (c == 'đ') return 'd';
        if (CharToParts.TryGetValue(c, out var p)) return p.baseVowel;
        return c;
    }

    private static bool IsQwertyAdjacent(char a, char b)
    {
        if (a == b) return true;
        return QwertyNeighbors.TryGetValue(a, out string? nbs) && nbs.IndexOf(b) >= 0;
    }

    private static string? TryNormalizeTonePlacement(string lower)
    {
        int i = 0;
        if (lower.StartsWith("qu") && lower.Length > 2 && IsVowelChar(lower[2])) i = 2;
        else if (lower.StartsWith("gi") && lower.Length > 2 && IsVowelChar(lower[2])) i = 2;
        else while (i < lower.Length && !IsVowelChar(lower[i])) i++;

        int vStart = i;
        while (i < lower.Length && IsVowelChar(lower[i])) i++;
        if (i - vStart < 2) return null;

        string onset = lower.Substring(0, vStart);
        string vowelSpan = lower.Substring(vStart, i - vStart);
        string coda = lower.Substring(i);

        int foundTone = 0;
        var plain = new List<(char baseVowel, char mod)>();
        foreach (char vc in vowelSpan)
        {
            if (!CharToParts.TryGetValue(vc, out var p)) return null;
            if (p.tone != 0) foundTone = p.tone;
            plain.Add((p.baseVowel, p.mod));
        }

        // Upgrade 'uo' with horn on only one vowel to 'ươ' when followed by coda (e.g. "trưòng", "nứơc")
        if (plain.Count == 2 && plain[0].baseVowel == 'u' && plain[1].baseVowel == 'o' &&
            (plain[0].mod == 'w' || plain[1].mod == 'w') && !string.IsNullOrEmpty(coda))
        {
            plain[0] = ('u', 'w');
            plain[1] = ('o', 'w');
        }

        int targetIdx = 0;
        if (plain.Count == 2)
        {
            bool hasMod0 = plain[0].mod != '\0';
            bool hasMod1 = plain[1].mod != '\0';
            if (hasMod1) targetIdx = 1;
            else if (hasMod0) targetIdx = 0;
            else if (!string.IsNullOrEmpty(coda)) targetIdx = 1;
            else if ((plain[0].baseVowel == 'o' && plain[1].baseVowel is 'a' or 'e') ||
                     (plain[0].baseVowel == 'u' && plain[1].baseVowel == 'y')) targetIdx = 1;
            else targetIdx = 0;
        }
        else if (plain.Count >= 3)
        {
            int modIdx = -1;
            for (int k = 0; k < plain.Count; k++)
            {
                if (plain[k].mod != '\0') modIdx = k;
            }
            targetIdx = modIdx >= 0 ? modIdx : 1;
        }

        var sb = new StringBuilder(onset);
        for (int k = 0; k < plain.Count; k++)
        {
            int t = (k == targetIdx) ? foundTone : 0;
            if (!PartsToChar.TryGetValue((plain[k].baseVowel, plain[k].mod, t), out char mapped))
            {
                return null;
            }
            sb.Append(mapped);
        }
        sb.Append(coda);
        return sb.ToString();
    }

    private static bool IsVowelChar(char c) => CharToParts.ContainsKey(char.ToLowerInvariant(c));

    private static string MatchCasing(string original, string replacement)
    {
        bool allUpper = true;
        foreach (char c in original)
        {
            if (char.IsLetter(c) && !char.IsUpper(c)) { allUpper = false; break; }
        }
        if (allUpper) return replacement.ToUpperInvariant();

        if (char.IsUpper(original[0]) && replacement.Length > 0)
        {
            return char.ToUpperInvariant(replacement[0]) + replacement.Substring(1);
        }
        return replacement;
    }
}
