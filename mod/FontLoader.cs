using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OperatorRuPro
{
    internal static class FontLoader
    {
        internal static TMP_FontAsset CyrillicFallback;
        private static readonly HashSet<int> PatchedFontIds = new();
        private static string _activeFontName = "";

        internal static readonly string[] AvailableFonts = { "Bahnschrift", "Segoe UI", "Tahoma", "Arial" };

        internal static void EnsureFont(string preferredFont)
        {
            if (string.IsNullOrEmpty(preferredFont))
                preferredFont = "Bahnschrift";

            if (CyrillicFallback != null && _activeFontName == preferredFont)
                return;

            try
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(preferredFont, 36)
                              ?? Font.CreateDynamicFontFromOSFont("Segoe UI", 36)
                              ?? Font.CreateDynamicFontFromOSFont("Arial", 36);

                if (osFont == null)
                {
                    Plugin.Logger.LogWarning("FontLoader: не найден системный шрифт с кириллицей.");
                    return;
                }

                var tmpFont = TMP_FontAsset.CreateFontAsset(osFont);
                tmpFont.name = $"OperatorRU_{preferredFont}";
                tmpFont.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                tmpFont.hideFlags = HideFlags.HideAndDontSave;

                UnityEngine.Object.DontDestroyOnLoad(osFont);
                UnityEngine.Object.DontDestroyOnLoad(tmpFont);

                CyrillicFallback = tmpFont;
                _activeFontName = preferredFont;
                PatchedFontIds.Clear();

                if (TMP_Settings.fallbackFontAssets == null)
                    TMP_Settings.fallbackFontAssets = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();

                if (!TMP_Settings.fallbackFontAssets.Contains(CyrillicFallback))
                    TMP_Settings.fallbackFontAssets.Add(CyrillicFallback);

                Plugin.Logger.LogInfo($"FontLoader: активен кириллический шрифт '{preferredFont}'.");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"FontLoader: ошибка создания шрифта — {ex.Message}");
            }
        }

        internal static void AttachTo(TMP_Text tmp)
        {
            if (tmp == null || tmp.font == null) return;
            EnsureFont(Plugin.Config.FontName);
            if (CyrillicFallback == null) return;

            int fontId = tmp.font.GetInstanceID();
            if (!PatchedFontIds.Add(fontId)) return;

            if (tmp.font.fallbackFontAssetTable == null)
                tmp.font.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();

            if (!tmp.font.fallbackFontAssetTable.Contains(CyrillicFallback))
                tmp.font.fallbackFontAssetTable.Add(CyrillicFallback);
        }
    }
}
