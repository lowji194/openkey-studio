using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenKeyStudio.Models;

public sealed class MacroItem
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public enum SpecialAppMode
{
    ForceEnglish = 0,
    ForceVietnamese = 1,
    BypassHook = 2
}

public sealed class SpecialAppRule
{
    public string ProcessExe { get; set; } = "";
    public string? ExePath { get; set; }
    public SpecialAppMode Mode { get; set; } = SpecialAppMode.ForceEnglish;
}

public sealed class AppConfig
{
    public static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "OpenKeyStudio");
    public static readonly string ConfigPath = Path.Combine(AppDataDir, "config.json");
    public static readonly string MacroPath = Path.Combine(AppDataDir, "macros.txt");

    public bool VietnameseEnabled { get; set; } = true;
    public bool FirstRunCompleted { get; set; } = false;
    public int InputType { get; set; } = 0; // 0=Telex, 1=VNI, 2=SimpleTelex1, 3=SimpleTelex2
    public int CodeTable { get; set; } = 0; // 0=Unicode, 1=TCVN3, 2=VNI-Windows, 3=UnicodeCompound, 4=CP1258
    public int SwitchHotkey { get; set; } = 0; // 0=Ctrl+Shift (mac dinh giong EVKey), 1=Alt+Z
    public bool BeepOnSwitch { get; set; } = false;

    public bool CheckSpelling { get; set; } = true;
    public bool RestoreIfWrongSpelling { get; set; } = true;
    public bool UseModernOrthography { get; set; } = true;
    public bool FreeMark { get; set; } = false;
    public bool QuickTelex { get; set; } = false;
    public bool AllowConsonantZFWJ { get; set; } = false;
    public bool QuickStartConsonant { get; set; } = false;
    public bool QuickEndConsonant { get; set; } = false;
    public bool FixRecommendBrowser { get; set; } = true;
    public bool RunWithWindows { get; set; } = false;
    public bool RunAsAdmin { get; set; } = false;

    // EVKey-style Special App Rules (explicit fixed rules per foreground app)
    public bool UseSpecialAppRules { get; set; } = true;
    public List<SpecialAppRule> SpecialRules { get; set; } = new();

    public bool UseMacro { get; set; } = true;
    public bool UseMacroInEnglishMode { get; set; } = true;
    public bool AutoCapsMacro { get; set; } = false;

    // Laban Key-style smart typing & autocorrect
    public bool AutoCapitalizeSentence { get; set; } = true;
    public bool DoubleSpaceToPeriod { get; set; } = true;
    public bool AutoFixSpelling { get; set; } = true;

    // Emulator 1-Channel Bridge settings (LDPlayer, Nox, MuMu, BlueStacks, MEmu)
    public bool LdBridgeEnabled { get; set; } = true;
    public bool LdAutoDetect { get; set; } = true;
    public bool LdInstantClipboardPaste { get; set; } = true;
    public bool LdForceSocketMode { get; set; } = false;
    public string LdAdbPath { get; set; } = "";
    public string LdSerial { get; set; } = "";
    public int LdPort { get; set; } = 28991;

    // GitHub Cloud Sync metadata (access token is stored separately via Windows DPAPI)
    public bool CloudAutoSyncEnabled { get; set; } = true;
    public string CloudGistId { get; set; } = "";
    public string CloudGitHubUser { get; set; } = "";
    public DateTime? CloudLastSyncUtc { get; set; }
    public DateTime? CloudRemoteUpdatedAtUtc { get; set; }
    public DateTime LocalModifiedUtc { get; set; } = DateTime.UtcNow;

    [field: JsonIgnore]
    public event Action<bool>? Saved;

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null)
                {
                    cfg.SpecialRules ??= new List<SpecialAppRule>();
                    return cfg;
                }
            }
        }
        catch { }
        return new AppConfig();
    }

    public void Save(bool markLocalChange = true)
    {
        try
        {
            if (markLocalChange)
            {
                LocalModifiedUtc = DateTime.UtcNow;
            }
            Directory.CreateDirectory(AppDataDir);
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
            Saved?.Invoke(markLocalChange);
        }
        catch { }
    }
}
