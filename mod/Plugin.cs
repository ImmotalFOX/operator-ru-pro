using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OperatorRuPro
{
    public class ModConfig
    {
        public bool Enabled { get; set; } = true;
        public bool AutoCollect { get; set; } = true;
        public bool AutoFitLongText { get; set; } = true;
        public bool DebugHighlight { get; set; } = false;
        public bool AutoUpdateDict { get; set; } = true;
        public string FontName { get; set; } = "Bahnschrift";
        public string DictVersion { get; set; } = "0.0.0";
        public int AutoStopIdleSeconds { get; set; } = 300;
        public int MinEntriesBeforeAutoStop { get; set; } = 200;
    }

    public class PatternRule
    {
        public string Pattern { get; set; }
        public string Replacement { get; set; }
        internal Regex Compiled;
    }

    public class IgnoreData
    {
        public List<string> exact { get; set; } = new();
        public List<string> regex { get; set; } = new();
    }

    public class ManifestData
    {
        public string mod_version { get; set; }
        public string dict_version { get; set; }
        public string download_url { get; set; }
        public string dict_url { get; set; }
        public string patterns_url { get; set; }
        public string ignore_url { get; set; }
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.immotalfox.operator.rupro";
        public const string PluginName = "Operator RU Pro";
        public const string PluginVersion = "2.0.0";
        private const string ManifestUrl = "https://raw.githubusercontent.com/ImmotalFOX/operator-ru-pro/main/manifest.json";

        internal static ManualLogSource Logger;
        internal static string ModDir;
        internal static string ConfigPath;
        internal static string DictPath;
        internal static string PatternsPath;
        internal static string IgnorePath;
        internal static string UntranslatedPath;

        internal static ModConfig Config = new();
        internal static Dictionary<string, string> Translations = new(StringComparer.Ordinal);
        internal static HashSet<string> TranslatedValues = new(StringComparer.Ordinal);
        internal static List<PatternRule> Patterns = new();
        internal static HashSet<string> IgnoreExact = new(StringComparer.OrdinalIgnoreCase);
        internal static List<Regex> IgnoreRegex = new();
        internal static HashSet<string> UntranslatedSet = new(StringComparer.Ordinal);

        internal static Dictionary<int, string> Originals = new();
        internal static ConcurrentQueue<string> PendingWriteQueue = new();
        internal static DateTime LastNewStringUtc = DateTime.UtcNow;
        internal static string UpdateNotice = "";

        private static readonly Regex RichTagWrapRegex = new(@"^(\s*(?:<[^>]+>)+)(.*?)((?:</[^>]+>)+\s*)$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public override void Load()
        {
            Logger = Log;
            ModDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            ConfigPath = Path.Combine(ModDir, "config.json");
            DictPath = Path.Combine(ModDir, "ru.json");
            PatternsPath = Path.Combine(ModDir, "patterns.json");
            IgnorePath = Path.Combine(ModDir, "ignore.json");
            UntranslatedPath = Path.Combine(ModDir, "untranslated.json");

            CrashGuard.Initialize(ModDir);
            LoadAll();

            // Авто-пробуждение сбора, если игра обновилась
            string currentVer = Application.version ?? "";
            if (!string.IsNullOrEmpty(currentVer) && CrashGuard.State.LastGameVersion != currentVer)
            {
                if (!Config.AutoCollect)
                {
                    Config.AutoCollect = true;
                    SaveConfig();
                    Logger.LogInfo($"Обнаружен новый билд игры ({currentVer}). AutoCollect временно включён.");
                }
                CrashGuard.State.LastGameVersion = currentVer;
                CrashGuard.SaveState();
            }

            ClassInjector.RegisterTypeInIl2Cpp<TranslatorMenu>();
            AddComponent<TranslatorMenu>();

            Application.quitting += (Action)CrashGuard.MarkCleanExit;

            if (!CrashGuard.IsSafeMode)
                ApplyPatchesSafe();

            Task.Run(BackgroundFlushLoop);
            if (Config.AutoUpdateDict)
                Task.Run(CheckOtaUpdateAsync);

            Logger.LogInfo($"{PluginName} v{PluginVersion} ready | Dict: {Translations.Count} | Ignore: {IgnoreExact.Count}/{IgnoreRegex.Count} | SafeMode: {CrashGuard.IsSafeMode}");
        }

        private static void ApplyPatchesSafe()
        {
            var harmony = new Harmony(PluginGuid);

            TryPatch(harmony, typeof(Patch_TMP_Setter), "TMP_Text.text");
            TryPatch(harmony, typeof(Patch_TMP_SetText), "TMP_Text.SetText");
            TryPatch(harmony, typeof(Patch_LegacyText_Setter), "UI.Text.text");
        }

        private static void TryPatch(Harmony harmony, Type patchType, string label)
        {
            try
            {
                harmony.CreateClassProcessor(patchType).Patch();
            }
            catch (Exception ex)
            {
                string msg = $"Патч {label} пропущен: {ex.Message}";
                CrashGuard.PatchWarnings.Add(msg);
                Logger.LogWarning($"PatchSentinel: {msg}");
            }
        }

        internal static void LoadAll()
        {
            if (File.Exists(ConfigPath))
                Config = JsonSerializer.Deserialize<ModConfig>(File.ReadAllText(ConfigPath), JsonOpts) ?? new ModConfig();
            else
                SaveConfig();

            if (!File.Exists(DictPath))
                File.WriteAllText(DictPath, JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["Settings"] = "Настройки",
                    ["Video & graphics"] = "Видео и графика",
                    ["Camera & image"] = "Камера и изображение",
                    ["Controls"] = "Управление",
                    ["Player"] = "Игрок",
                    ["Audio"] = "Звук",
                    ["Done"] = "Готово",
                    ["Back"] = "Назад"
                }, JsonOpts));

            var rawDict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(DictPath)) ?? new();
            Translations = new Dictionary<string, string>(rawDict, StringComparer.Ordinal);
            TranslatedValues = new HashSet<string>(Translations.Values, StringComparer.Ordinal);

            if (!File.Exists(PatternsPath))
                File.WriteAllText(PatternsPath, "[]");

            var rawPatterns = JsonSerializer.Deserialize<List<PatternRule>>(File.ReadAllText(PatternsPath)) ?? new();
            foreach (var p in rawPatterns)
                if (!string.IsNullOrEmpty(p.Pattern))
                    p.Compiled = new Regex(p.Pattern, RegexOptions.Compiled);
            Patterns = rawPatterns;

            if (!File.Exists(IgnorePath))
                File.WriteAllText(IgnorePath, JsonSerializer.Serialize(new IgnoreData(), JsonOpts));

            var ign = JsonSerializer.Deserialize<IgnoreData>(File.ReadAllText(IgnorePath)) ?? new IgnoreData();
            IgnoreExact = new HashSet<string>(ign.exact ?? new(), StringComparer.OrdinalIgnoreCase);
            IgnoreRegex.Clear();
            foreach (var r in ign.regex ?? new())
                if (!string.IsNullOrEmpty(r))
                    IgnoreRegex.Add(new Regex(r, RegexOptions.Compiled | RegexOptions.IgnoreCase));

            if (File.Exists(UntranslatedPath))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(UntranslatedPath)) ?? new();
                UntranslatedSet = new HashSet<string>(list, StringComparer.Ordinal);
            }
        }

        internal static void SaveConfig()
        {
            try { File.WriteAllText(ConfigPath, JsonSerializer.Serialize(Config, JsonOpts)); } catch { }
        }

        internal static void FlushUntranslatedNow()
        {
            bool changed = false;
            while (PendingWriteQueue.TryDequeue(out string item))
            {
                if (UntranslatedSet.Add(item))
                    changed = true;
            }
            if (changed)
            {
                try { File.WriteAllText(UntranslatedPath, JsonSerializer.Serialize(UntranslatedSet, JsonOpts)); } catch { }
            }
        }

        private static async Task CheckOtaUpdateAsync()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                string manifestJson = await http.GetStringAsync(ManifestUrl);
                var manifest = JsonSerializer.Deserialize<ManifestData>(manifestJson);
                if (manifest == null) return;

                if (!string.IsNullOrEmpty(manifest.mod_version) && manifest.mod_version != PluginVersion)
                    UpdateNotice = $"Доступна версия мода {manifest.mod_version}";

                if (!string.IsNullOrEmpty(manifest.dict_version) && manifest.dict_version != Config.DictVersion)
                {
                    if (!string.IsNullOrEmpty(manifest.dict_url))
                        File.WriteAllText(DictPath, await http.GetStringAsync(manifest.dict_url));
                    if (!string.IsNullOrEmpty(manifest.patterns_url))
                        File.WriteAllText(PatternsPath, await http.GetStringAsync(manifest.patterns_url));
                    if (!string.IsNullOrEmpty(manifest.ignore_url))
                        File.WriteAllText(IgnorePath, await http.GetStringAsync(manifest.ignore_url));

                    Config.DictVersion = manifest.dict_version;
                    SaveConfig();
                    LoadAll();
                    Logger.LogInfo($"OTA: словари обновлены до {manifest.dict_version}");
                }
            }
            catch
            {
                // Без интернета мод тихо работает 100% локально
            }
        }

        private static async Task BackgroundFlushLoop()
        {
            while (true)
            {
                await Task.Delay(10000);
                try
                {
                    FlushUntranslatedNow();
                    if (Config.AutoCollect &&
                        Translations.Count >= Config.MinEntriesBeforeAutoStop &&
                        PendingWriteQueue.IsEmpty &&
                        (DateTime.UtcNow - LastNewStringUtc).TotalSeconds >= Config.AutoStopIdleSeconds)
                    {
                        Config.AutoCollect = false;
                        SaveConfig();
                        Logger.LogInfo("AutoCollect автоматически отключён: максимум совпадений достигнут.");
                    }
                }
                catch { }
            }
        }

        private static bool ShouldIgnore(string text)
        {
            if (IgnoreExact.Contains(text)) return true;
            if (double.TryParse(text.TrimEnd('%', 's', 'm', ' '), out _)) return true;
            for (int i = 0; i < IgnoreRegex.Count; i++)
                if (IgnoreRegex[i].IsMatch(text)) return true;
            return false;
        }

        internal static string ProcessText(int instanceId, string rawText, out bool wasTranslated)
        {
            wasTranslated = false;
            if (string.IsNullOrWhiteSpace(rawText) || rawText.Length <= 1)
                return rawText;

            if (TranslatedValues.Contains(rawText))
            {
                wasTranslated = true;
                return rawText;
            }

            if (!Originals.ContainsKey(instanceId))
                Originals[instanceId] = rawText;

            if (!Config.Enabled)
                return Originals.TryGetValue(instanceId, out string orig) ? orig : rawText;

            // Временно снимаем внешние Rich Text теги (<color=...>...</color>)
            string prefix = "";
            string core = rawText;
            string suffix = "";
            var wrap = RichTagWrapRegex.Match(rawText);
            if (wrap.Success)
            {
                prefix = wrap.Groups[1].Value;
                core = wrap.Groups[2].Value;
                suffix = wrap.Groups[3].Value;
            }

            if (ShouldIgnore(core))
                return rawText;

            if (Translations.TryGetValue(core, out string exact))
            {
                wasTranslated = true;
                return prefix + exact + suffix;
            }

            for (int i = 0; i < Patterns.Count; i++)
            {
                var rule = Patterns[i];
                if (rule.Compiled != null && rule.Compiled.IsMatch(core))
                {
                    wasTranslated = true;
                    return prefix + rule.Compiled.Replace(core, rule.Replacement) + suffix;
                }
            }

            if (Config.AutoCollect && !UntranslatedSet.Contains(core))
            {
                LastNewStringUtc = DateTime.UtcNow;
                PendingWriteQueue.Enqueue(core);
            }

            if (Config.DebugHighlight)
                return $"<color=#FF40FF>{rawText}</color>";

            return rawText;
        }

        internal static void ApplyAutoFit(TMP_Text tmp, string original, string translated)
        {
            if (!Config.AutoFitLongText || tmp == null) return;
            if (translated.Length > original.Length * 1.15f && tmp.fontSize > 10f && !tmp.enableAutoSizing)
            {
                tmp.enableAutoSizing = true;
                tmp.fontSizeMax = tmp.fontSize;
                tmp.fontSizeMin = Mathf.Max(8f, tmp.fontSize * 0.80f);
            }
        }

        internal static void RefreshActiveScene()
        {
            foreach (var tmp in UnityEngine.Object.FindObjectsOfType<TMP_Text>())
            {
                if (tmp == null) continue;
                FontLoader.AttachTo(tmp);
                int id = tmp.GetInstanceID();
                string baseText = Originals.TryGetValue(id, out string orig) ? orig : tmp.text;
                if (!Config.Enabled)
                {
                    tmp.text = baseText;
                    continue;
                }
                string res = ProcessText(id, baseText, out bool ok);
                if (ok) ApplyAutoFit(tmp, baseText, res);
                tmp.text = res;
            }

            foreach (var uiText in UnityEngine.Object.FindObjectsOfType<Text>())
            {
                if (uiText == null) continue;
                int id = uiText.GetInstanceID();
                string baseText = Originals.TryGetValue(id, out string orig) ? orig : uiText.text;
                uiText.text = Config.Enabled ? ProcessText(id, baseText, out _) : baseText;
            }
        }

        internal static double GetCoveragePercent()
        {
            int total = Translations.Count + UntranslatedSet.Count;
            return total == 0 ? 100.0 : (double)Translations.Count / total * 100.0;
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.text), MethodType.Setter)]
    public static class Patch_TMP_Setter
    {
        [HarmonyPrefix]
        public static void Prefix(TMP_Text __instance, ref string value)
        {
            if (__instance == null) return;
            FontLoader.AttachTo(__instance);
            string original = value;
            string result = Plugin.ProcessText(__instance.GetInstanceID(), value, out bool ok);
            if (ok) Plugin.ApplyAutoFit(__instance, original, result);
            value = result;
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.SetText), typeof(string), typeof(bool))]
    public static class Patch_TMP_SetText
    {
        [HarmonyPrefix]
        public static void Prefix(TMP_Text __instance, ref string sourceText)
        {
            if (__instance == null) return;
            FontLoader.AttachTo(__instance);
            string original = sourceText;
            string result = Plugin.ProcessText(__instance.GetInstanceID(), sourceText, out bool ok);
            if (ok) Plugin.ApplyAutoFit(__instance, original, result);
            sourceText = result;
        }
    }

    [HarmonyPatch(typeof(Text), nameof(Text.text), MethodType.Setter)]
    public static class Patch_LegacyText_Setter
    {
        [HarmonyPrefix]
        public static void Prefix(Text __instance, ref string value)
        {
            if (__instance != null)
                value = Plugin.ProcessText(__instance.GetInstanceID(), value, out _);
        }
    }
}
