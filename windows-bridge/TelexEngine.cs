using System;
using System.Collections.Generic;
using System.Text;

namespace LdVnBridge;

public sealed class TelexEngine
{
    public enum Tone { None = 0, Acute = 1, Grave = 2, Hook = 3, Tilde = 4, Dot = 5 }

    private sealed class VowelSlot
    {
        public char BaseChar;   // lowercase 'a','e','i','o','u','y'
        public char ModChar;    // 'a','e','o','w' or '\0'
        public bool IsUpper;
    }

    private readonly List<char> _rawKeys = new();
    private string _displayed = "";
    private bool _bypassForWord = false;

    // Precomposed Vietnamese vowel map: (base, mod, tone) -> lowercase char
    private static readonly Dictionary<(char baseChar, char mod, Tone tone), char> VowelTable = new()
    {
        // a
        {('a', '\0', Tone.None), 'a'}, {('a', '\0', Tone.Acute), 'á'}, {('a', '\0', Tone.Grave), 'à'},
        {('a', '\0', Tone.Hook), 'ả'}, {('a', '\0', Tone.Tilde), 'ã'}, {('a', '\0', Tone.Dot), 'ạ'},
        // â
        {('a', 'a', Tone.None), 'â'}, {('a', 'a', Tone.Acute), 'ấ'}, {('a', 'a', Tone.Grave), 'ầ'},
        {('a', 'a', Tone.Hook), 'ẩ'}, {('a', 'a', Tone.Tilde), 'ẫ'}, {('a', 'a', Tone.Dot), 'ậ'},
        // ă
        {('a', 'w', Tone.None), 'ă'}, {('a', 'w', Tone.Acute), 'ắ'}, {('a', 'w', Tone.Grave), 'ằ'},
        {('a', 'w', Tone.Hook), 'ẳ'}, {('a', 'w', Tone.Tilde), 'ẵ'}, {('a', 'w', Tone.Dot), 'ặ'},
        // e
        {('e', '\0', Tone.None), 'e'}, {('e', '\0', Tone.Acute), 'é'}, {('e', '\0', Tone.Grave), 'è'},
        {('e', '\0', Tone.Hook), 'ẻ'}, {('e', '\0', Tone.Tilde), 'ẽ'}, {('e', '\0', Tone.Dot), 'ẹ'},
        // ê
        {('e', 'e', Tone.None), 'ê'}, {('e', 'e', Tone.Acute), 'ế'}, {('e', 'e', Tone.Grave), 'ề'},
        {('e', 'e', Tone.Hook), 'ể'}, {('e', 'e', Tone.Tilde), 'ễ'}, {('e', 'e', Tone.Dot), 'ệ'},
        // i
        {('i', '\0', Tone.None), 'i'}, {('i', '\0', Tone.Acute), 'í'}, {('i', '\0', Tone.Grave), 'ì'},
        {('i', '\0', Tone.Hook), 'ỉ'}, {('i', '\0', Tone.Tilde), 'ĩ'}, {('i', '\0', Tone.Dot), 'ị'},
        // o
        {('o', '\0', Tone.None), 'o'}, {('o', '\0', Tone.Acute), 'ó'}, {('o', '\0', Tone.Grave), 'ò'},
        {('o', '\0', Tone.Hook), 'ỏ'}, {('o', '\0', Tone.Tilde), 'õ'}, {('o', '\0', Tone.Dot), 'ọ'},
        // ô
        {('o', 'o', Tone.None), 'ô'}, {('o', 'o', Tone.Acute), 'ố'}, {('o', 'o', Tone.Grave), 'ồ'},
        {('o', 'o', Tone.Hook), 'ổ'}, {('o', 'o', Tone.Tilde), 'ỗ'}, {('o', 'o', Tone.Dot), 'ộ'},
        // ơ
        {('o', 'w', Tone.None), 'ơ'}, {('o', 'w', Tone.Acute), 'ớ'}, {('o', 'w', Tone.Grave), 'ờ'},
        {('o', 'w', Tone.Hook), 'ở'}, {('o', 'w', Tone.Tilde), 'ỡ'}, {('o', 'w', Tone.Dot), 'ợ'},
        // u
        {('u', '\0', Tone.None), 'u'}, {('u', '\0', Tone.Acute), 'ú'}, {('u', '\0', Tone.Grave), 'ù'},
        {('u', '\0', Tone.Hook), 'ủ'}, {('u', '\0', Tone.Tilde), 'ũ'}, {('u', '\0', Tone.Dot), 'ụ'},
        // ư
        {('u', 'w', Tone.None), 'ư'}, {('u', 'w', Tone.Acute), 'ứ'}, {('u', 'w', Tone.Grave), 'ừ'},
        {('u', 'w', Tone.Hook), 'ử'}, {('u', 'w', Tone.Tilde), 'ữ'}, {('u', 'w', Tone.Dot), 'ự'},
        // y
        {('y', '\0', Tone.None), 'y'}, {('y', '\0', Tone.Acute), 'ý'}, {('y', '\0', Tone.Grave), 'ỳ'},
        {('y', '\0', Tone.Hook), 'ỷ'}, {('y', '\0', Tone.Tilde), 'ỹ'}, {('y', '\0', Tone.Dot), 'ỵ'},
    };

    private static readonly Dictionary<char, (char baseChar, char mod, Tone tone)> ReverseVowelMap = BuildReverseMap();

    private static Dictionary<char, (char baseChar, char mod, Tone tone)> BuildReverseMap()
    {
        var map = new Dictionary<char, (char, char, Tone)>();
        foreach (var kv in VowelTable)
        {
            map[kv.Value] = kv.Key;
            map[char.ToUpperInvariant(kv.Value)] = kv.Key;
        }
        return map;
    }

    public string CurrentWord => _displayed;
    public bool HasBuffer => _displayed.Length > 0;

    public void Reset()
    {
        _rawKeys.Clear();
        _displayed = "";
        _bypassForWord = false;
    }

    public (int delCount, string commitText) ProcessChar(char ch)
    {
        if (!IsAsciiLetter(ch))
        {
            Reset();
            return (0, ch.ToString());
        }

        string prev = _displayed;
        _rawKeys.Add(ch);

        if (_bypassForWord)
        {
            _displayed = prev + ch;
            return (0, ch.ToString());
        }

        string next = ComposeFromRaw(_rawKeys, out bool shouldBypass);
        if (shouldBypass)
        {
            _bypassForWord = true;
            if (string.IsNullOrEmpty(next))
            {
                next = new string(_rawKeys.ToArray());
            }
        }

        _displayed = next;
        return ComputeDiff(prev, next);
    }

    public (bool handled, int delCount, string commitText) ProcessBackspace()
    {
        if (_displayed.Length == 0)
        {
            return (false, 0, "");
        }

        string prev = _displayed;
        if (_bypassForWord)
        {
            if (_rawKeys.Count > 0) _rawKeys.RemoveAt(_rawKeys.Count - 1);
            _displayed = prev.Substring(0, prev.Length - 1);
            if (_displayed.Length == 0) _bypassForWord = false;
            return (true, 1, "");
        }

        // Standard Vietnamese IME behavior: Backspace deletes the last visible character
        // and rebuilds rawKeys cleanly from the remaining displayed string.
        string remaining = prev.Substring(0, prev.Length - 1);
        RebuildFromDisplayed(remaining);
        _displayed = remaining;
        return (true, 1, "");
    }

    private void RebuildFromDisplayed(string remaining)
    {
        _rawKeys.Clear();
        _bypassForWord = false;
        if (remaining.Length == 0) return;

        // Reconstruct raw Telex sequence matching `remaining` so subsequent modifiers/tones still work!
        Tone pendingTone = Tone.None;
        foreach (char c in remaining)
        {
            char lc = char.ToLowerInvariant(c);
            bool up = char.IsUpper(c);
            if (lc == 'đ')
            {
                _rawKeys.Add(up ? 'D' : 'd');
                _rawKeys.Add(up ? 'D' : 'd');
            }
            else if (ReverseVowelMap.TryGetValue(c, out var info))
            {
                _rawKeys.Add(up ? char.ToUpperInvariant(info.baseChar) : info.baseChar);
                if (info.mod != '\0')
                {
                    _rawKeys.Add(info.mod);
                }
                if (info.tone != Tone.None)
                {
                    pendingTone = info.tone;
                }
            }
            else
            {
                _rawKeys.Add(c);
            }
        }
        if (pendingTone != Tone.None)
        {
            _rawKeys.Add(ToneToChar(pendingTone));
        }
    }

    private static char ToneToChar(Tone t) => t switch
    {
        Tone.Acute => 's',
        Tone.Grave => 'f',
        Tone.Hook => 'r',
        Tone.Tilde => 'x',
        Tone.Dot => 'j',
        _ => '\0'
    };

    private static Tone CharToTone(char lc) => lc switch
    {
        's' => Tone.Acute,
        'f' => Tone.Grave,
        'r' => Tone.Hook,
        'x' => Tone.Tilde,
        'j' => Tone.Dot,
        _ => Tone.None
    };

    private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    private static bool IsBaseVowel(char lc) => lc is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';

    private static string ComposeFromRaw(List<char> keys, out bool bypass)
    {
        bypass = false;

        // State of the syllable being built
        var onset = new List<char>();      // consonants before vowel nucleus (e.g. 'tr', 'ng', 'd'/'đ', 'qu', 'gi')
        bool dBarred = false;
        bool dUndone = false;

        var vowels = new List<VowelSlot>();
        var coda = new List<char>();       // consonants after vowel nucleus
        Tone tone = Tone.None;

        bool sawVowel = false;
        bool sawCoda = false;
        bool toneUndone = false;
        char lastActionKey = '\0';         // tracks double-undo for 'a','e','o','w','d', or tone keys

        // Helper to render current syllable
        string Render()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < onset.Count; i++)
            {
                if (i == 0 && dBarred)
                {
                    sb.Append(char.IsUpper(onset[0]) ? 'Đ' : 'đ');
                }
                else
                {
                    sb.Append(onset[i]);
                }
            }

            int toneIdx = PickToneIndex(onset, vowels, coda);
            for (int i = 0; i < vowels.Count; i++)
            {
                var v = vowels[i];
                Tone t = (i == toneIdx) ? tone : Tone.None;
                if (!VowelTable.TryGetValue((v.BaseChar, v.ModChar, t), out char mapped))
                {
                    mapped = VowelTable[(v.BaseChar, v.ModChar, Tone.None)];
                }
                sb.Append(v.IsUpper ? char.ToUpperInvariant(mapped) : mapped);
            }

            foreach (char c in coda)
            {
                sb.Append(c);
            }
            return sb.ToString();
        }

        for (int idx = 0; idx < keys.Count; idx++)
        {
            char raw = keys[idx];
            char lc = char.ToLowerInvariant(raw);
            bool isUp = char.IsUpper(raw);

            // 1. Tone keys: s, f, r, x, j, z
            if (sawVowel && !toneUndone && (lc is 's' or 'f' or 'r' or 'x' or 'j' or 'z'))
            {
                if (lc == 'z')
                {
                    if (tone != Tone.None)
                    {
                        tone = Tone.None;
                        lastActionKey = 'z';
                        continue;
                    }
                    bypass = true;
                    return "";
                }

                Tone req = CharToTone(lc);
                if (tone == req)
                {
                    // Pressing same tone key twice undoes tone and outputs the literal key
                    tone = Tone.None;
                    toneUndone = true;
                    coda.Add(raw);
                    sawCoda = true;
                    lastActionKey = '\0';
                    continue;
                }
                else
                {
                    tone = req;
                    lastActionKey = lc;
                    continue;
                }
            }

            // 2. 'dd' -> 'đ' (only at start of onset when onset == ['d'] or ['D'])
            if (lc == 'd' && !sawCoda && onset.Count == 1 && char.ToLowerInvariant(onset[0]) == 'd' && !dUndone)
            {
                if (!dBarred)
                {
                    dBarred = true;
                    lastActionKey = 'd';
                    continue;
                }
                else if (lastActionKey == 'd')
                {
                    // 'ddd' -> 'dd'
                    dBarred = false;
                    dUndone = true;
                    onset.Add(raw);
                    lastActionKey = '\0';
                    continue;
                }
            }

            // 3. Vowel modifiers: a->â, e->ê, o->ô, w->ă/ơ/ư
            if (lc is 'a' or 'e' or 'o' && sawVowel)
            {
                // Look for matching base vowel in current vowel cluster
                int matchIdx = -1;
                for (int vi = vowels.Count - 1; vi >= 0; vi--)
                {
                    if (vowels[vi].BaseChar == lc)
                    {
                        matchIdx = vi;
                        break;
                    }
                }

                if (matchIdx >= 0)
                {
                    var target = vowels[matchIdx];
                    if (target.ModChar == '\0' && !sawCoda)
                    {
                        // e.g. 'aa'->'â', 'ee'->'ê', 'oo'->'ô'
                        target.ModChar = lc;
                        lastActionKey = lc;
                        continue;
                    }
                    else if (target.ModChar == lc && lastActionKey == lc && !sawCoda)
                    {
                        // Double-undo: 'aaa' -> 'aa', 'eee' -> 'ee', 'ooo' -> 'oo'
                        target.ModChar = '\0';
                        vowels.Add(new VowelSlot { BaseChar = lc, ModChar = '\0', IsUpper = isUp });
                        lastActionKey = '\0';
                        continue;
                    }
                }
            }

            // 4. 'w' modifier: aw->ă, ow->ơ, uw->ư, uow->ươ, or standalone w->ư
            if (lc == 'w')
            {
                if (!sawVowel)
                {
                    // Standalone 'w' -> 'ư' (unless 'ww' -> 'w')
                    vowels.Add(new VowelSlot { BaseChar = 'u', ModChar = 'w', IsUpper = isUp });
                    sawVowel = true;
                    lastActionKey = 'w';
                    continue;
                }

                // Check for 'uow' -> 'ươ'
                bool appliedW = false;
                if (vowels.Count >= 2)
                {
                    for (int vi = 0; vi < vowels.Count - 1; vi++)
                    {
                        if (vowels[vi].BaseChar == 'u' && vowels[vi + 1].BaseChar == 'o' &&
                            vowels[vi].ModChar == '\0' && vowels[vi + 1].ModChar == '\0')
                        {
                            vowels[vi].ModChar = 'w';
                            vowels[vi + 1].ModChar = 'w';
                            appliedW = true;
                            lastActionKey = 'w';
                            break;
                        }
                    }
                }

                if (!appliedW)
                {
                    // Find last modifiable vowel (a, o, u) without mod
                    for (int vi = vowels.Count - 1; vi >= 0; vi--)
                    {
                        if ((vowels[vi].BaseChar is 'a' or 'o' or 'u') && vowels[vi].ModChar == '\0')
                        {
                            vowels[vi].ModChar = 'w';
                            appliedW = true;
                            lastActionKey = 'w';
                            break;
                        }
                    }
                }

                if (appliedW) continue;

                // Double 'w' undo: if previous key was 'w' and modified a vowel, revert it!
                if (lastActionKey == 'w')
                {
                    // Check 'uoww' -> revert both u and o, or single 'aww' -> 'aw', 'ww' -> 'w'
                    if (vowels.Count == 1 && vowels[0].BaseChar == 'u' && vowels[0].ModChar == 'w' && idx == keys.Count - 1 ||
                        (vowels.Count == 1 && vowels[0].BaseChar == 'u' && vowels[0].ModChar == 'w' && keys.Count >= 2 && char.ToLowerInvariant(keys[idx - 1]) == 'w'))
                    {
                        // Check if 'w' originally created the 'u' (standalone 'w') vs 'uw'
                        // Look back in keys before the first 'w'
                        if (idx >= 1 && char.ToLowerInvariant(keys[idx - 1]) == 'w')
                        {
                            // Standalone 'w' followed by 'w' -> 'w'
                            bool wasStandalone = (idx == 1) || !IsBaseVowel(char.ToLowerInvariant(keys[idx - 2]));
                            if (wasStandalone)
                            {
                                vowels.RemoveAt(0);
                                if (vowels.Count == 0) sawVowel = false;
                                bypass = true;
                                return "";
                            }
                        }
                    }

                    // Revert last 'w' modification and append literal 'w'
                    for (int vi = vowels.Count - 1; vi >= 0; vi--)
                    {
                        if (vowels[vi].ModChar == 'w')
                        {
                            vowels[vi].ModChar = '\0';
                        }
                    }
                    bypass = true;
                    return "";
                }

                // Literal 'w' that doesn't fit Vietnamese
                bypass = true;
                return "";
            }

            // 5. Base vowels: a, e, i, o, u, y
            if (IsBaseVowel(lc))
            {
                if (sawCoda)
                {
                    // Vowel AFTER a coda consonant (e.g. 'telex', 'window', 'facebook') -> NOT a single Vietnamese syllable!
                    bypass = true;
                    return "";
                }

                // Handle 'qu' onset: if onset is ['q'] and vowels is ['u'], move 'u' into onset so 'qu' + vowel works cleanly!
                if (onset.Count == 1 && char.ToLowerInvariant(onset[0]) == 'q' &&
                    vowels.Count == 1 && vowels[0].BaseChar == 'u' && vowels[0].ModChar == '\0')
                {
                    onset.Add(vowels[0].IsUpper ? 'U' : 'u');
                    vowels.Clear();
                }
                // Handle 'gi' onset: if onset is ['g'] and vowels is ['i'], move 'i' into onset when another vowel follows ('gia', 'già')
                else if (onset.Count == 1 && char.ToLowerInvariant(onset[0]) == 'g' &&
                         vowels.Count == 1 && vowels[0].BaseChar == 'i' && vowels[0].ModChar == '\0')
                {
                    onset.Add(vowels[0].IsUpper ? 'I' : 'i');
                    vowels.Clear();
                }

                // Handle special 'uwo' typed as u -> w -> o (e.g. 'truowng' vs 'truwong'):
                // If prev vowel is 'ư' (u+w) and user types 'o', make it 'ươ' automatically? In Telex 'truowng' is u+o+w, 'truwong' is less common but 'ươ' is natural!
                if (lc == 'o' && vowels.Count == 1 && vowels[0].BaseChar == 'u' && vowels[0].ModChar == 'w')
                {
                    vowels.Add(new VowelSlot { BaseChar = 'o', ModChar = 'w', IsUpper = isUp });
                    lastActionKey = '\0';
                    continue;
                }

                vowels.Add(new VowelSlot { BaseChar = lc, ModChar = '\0', IsUpper = isUp });
                sawVowel = true;
                lastActionKey = '\0';
                continue;
            }

            // 6. Consonants
            if (!sawVowel)
            {
                onset.Add(raw);
                lastActionKey = '\0';
            }
            else
            {
                coda.Add(raw);
                sawCoda = true;
                lastActionKey = '\0';
            }
        }

        // Note: if bypass wasn't triggered, render result
        return Render();
    }

    private static int PickToneIndex(List<char> onset, List<VowelSlot> vowels, List<char> coda)
    {
        if (vowels.Count == 0) return -1;
        if (vowels.Count == 1) return 0;

        // If any vowel has a circumflex/breve/horn (â, ê, ô, ă, ơ, ư), prioritize it:
        // Note for 'ươ' (both have 'w' mod): tone always goes on 'ơ' (the second one).
        int modIdx = -1;
        for (int i = 0; i < vowels.Count; i++)
        {
            if (vowels[i].ModChar != '\0')
            {
                modIdx = i; // picks the last modified vowel, so 'ươ' picks 'ơ'!
            }
        }
        if (modIdx >= 0) return modIdx;

        if (vowels.Count == 2)
        {
            // If there is a coda consonant after the 2 vowels -> tone goes on the 2nd vowel (e.g. toán, hoàn, uyên)
            if (coda.Count > 0) return 1;

            // Open 2-vowel syllable: oa, oe, uy -> 2nd vowel (hòa, khỏe, thủy); others -> 1st vowel (chào, rùi, của, nói)
            char v0 = vowels[0].BaseChar;
            char v1 = vowels[1].BaseChar;
            if ((v0 == 'o' && (v1 == 'a' || v1 == 'e')) || (v0 == 'u' && v1 == 'y'))
            {
                return 1;
            }
            return 0;
        }

        // 3 vowels -> middle vowel (xoài, ngoáy, khuya -> index 1)
        return 1;
    }

    private static (int delCount, string commitText) ComputeDiff(string prev, string next)
    {
        int minLen = Math.Min(prev.Length, next.Length);
        int prefix = 0;
        while (prefix < minLen && prev[prefix] == next[prefix])
        {
            prefix++;
        }
        return (prev.Length - prefix, next.Substring(prefix));
    }
}
