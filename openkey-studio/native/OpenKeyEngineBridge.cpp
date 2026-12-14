#include "engine/Engine.h"
#include "engine/Macro.h"
#include "engine/Vietnamese.h"
#include "engine/SmartSwitchKey.h"
#include "engine/ConvertTool.h"

#include <stdint.h>
#include <string.h>
#include <string>
#include <vector>

// Globals required by OpenKey engine (matching AppDelegate.cpp defaults)
int vLanguage = 1;
int vInputType = 0;
int vFreeMark = 0;
int vCodeTable = 0;
int vCheckSpelling = 1;
int vUseModernOrthography = 1;
int vQuickTelex = 0;
int vSwitchKeyStatus = 0x5A00025A;
int vRestoreIfWrongSpelling = 1;
int vFixRecommendBrowser = 1;
int vUseMacro = 1;
int vUseMacroInEnglishMode = 1;
int vAutoCapsMacro = 1;
int vSendKeyStepByStep = 1;
int vUseSmartSwitchKey = 1;
int vUpperCaseFirstChar = 0;
int vTempOffSpelling = 0;
int vAllowConsonantZFWJ = 0;
int vQuickStartConsonant = 0;
int vQuickEndConsonant = 0;
int vOtherLanguage = 1;
int vRememberCode = 1;
int vTempOffOpenKey = 0;

static vKeyHookState* g_state = nullptr;

extern "C" {

struct OkConfig {
    int32_t language;
    int32_t inputType;
    int32_t codeTable;
    int32_t freeMark;
    int32_t checkSpelling;
    int32_t useModernOrthography;
    int32_t quickTelex;
    int32_t restoreIfWrongSpelling;
    int32_t useMacro;
    int32_t useMacroInEnglishMode;
    int32_t autoCapsMacro;
    int32_t upperCaseFirstChar;
    int32_t allowConsonantZFWJ;
    int32_t quickStartConsonant;
    int32_t quickEndConsonant;
    int32_t tempOffSpelling;
    int32_t tempOffOpenKey;
};

struct OkResult {
    int32_t code;            // vKeyHookState.code (0..5)
    int32_t backspaceCount;
    int32_t extCode;
    int32_t appendControlVk; // non-zero if trailing control key (Tab/Enter/Arrows) should be sent
    int32_t utf16Len;
    uint16_t utf16Text[256]; // UTF-16 output ready for LDPlayer commitText or SendInput Unicode
};

static void appendEngineToken(uint32_t token, std::vector<uint16_t>& outUtf16) {
    if (token & PURE_CHARACTER_MASK) {
        outUtf16.push_back((uint16_t)(token & 0xFFFF));
        return;
    }
    if (!(token & CHAR_CODE_MASK)) {
        uint16_t ch = keyCodeToCharacter(token);
        if (ch != 0) {
            outUtf16.push_back(ch);
        } else {
            // Fallback ASCII / control key code handled by caller when standalone
        }
        return;
    }

    uint16_t newChar = (uint16_t)(token & 0xFFFF);
    if (vCodeTable == 0) {
        outUtf16.push_back(newChar);
    } else if (vCodeTable == 1 || vCodeTable == 2 || vCodeTable == 4) {
        uint16_t hi = HIBYTE(newChar);
        uint16_t lo = LOBYTE(newChar);
        outUtf16.push_back(lo);
        if (hi > 32) {
            outUtf16.push_back(hi);
        }
    } else if (vCodeTable == 3) {
        uint16_t markIdx = (newChar >> 13);
        uint16_t base = newChar & 0x1FFF;
        outUtf16.push_back(base);
        if (markIdx > 0 && markIdx <= 5) {
            outUtf16.push_back(_unicodeCompoundMark[markIdx - 1]);
        }
    }
}

__declspec(dllexport) void __cdecl ok_init() {
    g_state = (vKeyHookState*)vKeyInit();
}

__declspec(dllexport) void __cdecl ok_set_config(const OkConfig* cfg) {
    if (!cfg) return;
    bool tableChanged = (vCodeTable != cfg->codeTable);
    vLanguage = cfg->language;
    vInputType = cfg->inputType;
    vCodeTable = cfg->codeTable;
    vFreeMark = cfg->freeMark;
    vCheckSpelling = cfg->checkSpelling;
    vUseModernOrthography = cfg->useModernOrthography;
    vQuickTelex = cfg->quickTelex;
    vRestoreIfWrongSpelling = cfg->restoreIfWrongSpelling;
    vUseMacro = cfg->useMacro;
    vUseMacroInEnglishMode = cfg->useMacroInEnglishMode;
    vAutoCapsMacro = cfg->autoCapsMacro;
    vUpperCaseFirstChar = cfg->upperCaseFirstChar;
    vAllowConsonantZFWJ = cfg->allowConsonantZFWJ;
    vQuickStartConsonant = cfg->quickStartConsonant;
    vQuickEndConsonant = cfg->quickEndConsonant;
    vTempOffSpelling = cfg->tempOffSpelling;
    vTempOffOpenKey = cfg->tempOffOpenKey;
    if (tableChanged) {
        onTableCodeChange();
    }
}

__declspec(dllexport) void __cdecl ok_get_config(OkConfig* cfg) {
    if (!cfg) return;
    cfg->language = vLanguage;
    cfg->inputType = vInputType;
    cfg->codeTable = vCodeTable;
    cfg->freeMark = vFreeMark;
    cfg->checkSpelling = vCheckSpelling;
    cfg->useModernOrthography = vUseModernOrthography;
    cfg->quickTelex = vQuickTelex;
    cfg->restoreIfWrongSpelling = vRestoreIfWrongSpelling;
    cfg->useMacro = vUseMacro;
    cfg->useMacroInEnglishMode = vUseMacroInEnglishMode;
    cfg->autoCapsMacro = vAutoCapsMacro;
    cfg->upperCaseFirstChar = vUpperCaseFirstChar;
    cfg->allowConsonantZFWJ = vAllowConsonantZFWJ;
    cfg->quickStartConsonant = vQuickStartConsonant;
    cfg->quickEndConsonant = vQuickEndConsonant;
    cfg->tempOffSpelling = vTempOffSpelling;
    cfg->tempOffOpenKey = vTempOffOpenKey;
}

__declspec(dllexport) void __cdecl ok_reset_session() {
    startNewSession();
}

__declspec(dllexport) void __cdecl ok_mouse_down() {
    vKeyHandleEvent(vKeyEvent::Mouse, vKeyEventState::MouseDown, 0);
}

__declspec(dllexport) void __cdecl ok_temp_off_spelling() {
    vTempOffSpellChecking();
}

__declspec(dllexport) void __cdecl ok_temp_off_engine(int32_t off) {
    vTempOffEngine(off != 0);
}

__declspec(dllexport) void __cdecl ok_handle_key(
    uint16_t vkCode,
    uint8_t capsStatus,
    int32_t otherControlKey,
    int32_t shiftPressed,
    OkResult* outResult
) {
    if (!outResult) return;
    memset(outResult, 0, sizeof(OkResult));
    if (!g_state) {
        ok_init();
    }

    if (vLanguage == 0) {
        if (vUseMacro && vUseMacroInEnglishMode) {
            vEnglishMode(vKeyEventState::KeyDown, vkCode, capsStatus != 0, otherControlKey != 0);
        } else {
            g_state->code = vDoNothing;
            return;
        }
    } else {
        vKeyHandleEvent(vKeyEvent::Keyboard, vKeyEventState::KeyDown, vkCode, capsStatus, otherControlKey != 0);
    }

    outResult->code = g_state->code;
    outResult->backspaceCount = g_state->backspaceCount;
    outResult->extCode = g_state->extCode;

    std::vector<uint16_t> out;
    if (g_state->code == vWillProcess || g_state->code == vRestore || g_state->code == vRestoreAndStartNewSession) {
        if (g_state->newCharCount > 0 && g_state->newCharCount <= MAX_BUFF) {
            for (int i = g_state->newCharCount - 1; i >= 0; i--) {
                appendEngineToken(g_state->charData[i], out);
            }
        }
        if (g_state->code == vRestore || g_state->code == vRestoreAndStartNewSession) {
            uint32_t trail = vkCode | (capsStatus != 0 ? CAPS_MASK : 0);
            uint16_t ch = keyCodeToCharacter(trail);
            if (ch != 0) {
                out.push_back(ch);
            } else {
                outResult->appendControlVk = vkCode;
            }
        }
        if (g_state->code == vRestoreAndStartNewSession) {
            startNewSession();
        }
    } else if (g_state->code == vReplaceMaro) {
        for (size_t i = 0; i < g_state->macroData.size(); i++) {
            appendEngineToken(g_state->macroData[i], out);
        }
        uint32_t trail = vkCode | (shiftPressed != 0 ? CAPS_MASK : 0);
        uint16_t ch = keyCodeToCharacter(trail);
        if (ch != 0) {
            out.push_back(ch);
        } else {
            outResult->appendControlVk = vkCode;
        }
    }

    int len = (int)out.size();
    if (len > 255) len = 255;
    outResult->utf16Len = len;
    if (len > 0) {
        memcpy(outResult->utf16Text, out.data(), len * sizeof(uint16_t));
    }
}

__declspec(dllexport) int32_t __cdecl ok_macro_add(const char* utf8Key, const char* utf8Content) {
    if (!utf8Key || !utf8Content) return 0;
    return addMacro(std::string(utf8Key), std::string(utf8Content)) ? 1 : 0;
}

__declspec(dllexport) int32_t __cdecl ok_macro_delete(const char* utf8Key) {
    if (!utf8Key) return 0;
    return deleteMacro(std::string(utf8Key)) ? 1 : 0;
}

__declspec(dllexport) void __cdecl ok_macro_clear() {
    std::vector<std::vector<Uint32>> keys;
    std::vector<std::string> texts;
    std::vector<std::string> contents;
    getAllMacro(keys, texts, contents);
    for (const auto& t : texts) {
        deleteMacro(t);
    }
}

__declspec(dllexport) void __cdecl ok_macro_load_file(const char* utf8Path, int32_t append) {
    if (!utf8Path) return;
    readFromFile(std::string(utf8Path), append != 0);
}

__declspec(dllexport) void __cdecl ok_macro_save_file(const char* utf8Path) {
    if (!utf8Path) return;
    saveToFile(std::string(utf8Path));
}

} // extern "C"
