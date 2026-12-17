using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OperatorRuPro
{
    public class TranslatorMenu : MonoBehaviour
    {
        public TranslatorMenu(IntPtr ptr) : base(ptr) { }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        private const int VK_F8 = 0x77;
        private const int VK_F9 = 0x78;

        private bool _showMenu;
        private bool _f8WasDown;
        private bool _f9WasDown;
        private Rect _windowRect = new(40, 40, 420, 430);

        private GUIStyle _bgStyle, _headerStyle, _btnStyle, _accentBtnStyle, _warnStyle, _barBgStyle, _barFillStyle;

        public void Update()
        {
            bool f8 = (GetAsyncKeyState(VK_F8) & 0x8000) != 0;
            if (f8 && !_f8WasDown) _showMenu = !_showMenu;
            _f8WasDown = f8;

            bool f9 = (GetAsyncKeyState(VK_F9) & 0x8000) != 0;
            if (f9 && !_f9WasDown && !CrashGuard.IsSafeMode)
            {
                Plugin.Config.Enabled = !Plugin.Config.Enabled;
                Plugin.SaveConfig();
                Plugin.RefreshActiveScene();
            }
            _f9WasDown = f9;
        }

        public void OnGUI()
        {
            if (!_showMenu) return;
            InitStyles();
            _windowRect = GUI.Window(91042, _windowRect, (GUI.WindowFunction)DrawWindow, "", _bgStyle);
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            GUILayout.Label($"OPERATOR // RU PRO v{Plugin.PluginVersion}", _headerStyle);

            if (!string.IsNullOrEmpty(Plugin.UpdateNotice))
                GUILayout.Label(Plugin.UpdateNotice, _warnStyle);

            if (CrashGuard.IsSafeMode)
            {
                GUILayout.Label("SAFE MODE: 2 вылета подряд. Патчи отключены.", _warnStyle);
                if (GUILayout.Button("Сбросить Safe Mode (перезапустите игру)", _btnStyle, GUILayout.Height(28)))
                    CrashGuard.ResetSafeMode();
            }

            if (CrashGuard.PatchWarnings.Count > 0)
                GUILayout.Label($"Внимание: пропущено патчей — {CrashGuard.PatchWarnings.Count}", _warnStyle);

            GUILayout.Space(6);
            double pct = Plugin.GetCoveragePercent();
            GUILayout.Label($"Переведено: {Plugin.Translations.Count}  |  Новых: {Plugin.UntranslatedSet.Count}  ({pct:F1}%)");

            Rect barRect = GUILayoutUtility.GetRect(380, 14);
            GUI.Box(barRect, "", _barBgStyle);
            Rect fillRect = new(barRect.x + 1, barRect.y + 1, (float)((barRect.width - 2) * (pct / 100.0)), barRect.height - 2);
            GUI.Box(fillRect, "", _barFillStyle);
            GUILayout.Space(8);

            if (GUILayout.Button(Plugin.Config.Enabled ? "Язык: РУССКИЙ (F9 — EN)" : "Language: ENGLISH (F9 — RU)",
                Plugin.Config.Enabled ? _accentBtnStyle : _btnStyle, GUILayout.Height(34)))
            {
                Plugin.Config.Enabled = !Plugin.Config.Enabled;
                Plugin.SaveConfig();
                Plugin.RefreshActiveScene();
            }

            GUILayout.Space(5);
            if (GUILayout.Button(Plugin.Config.AutoCollect ? "Авто-сбор строк: ВКЛ" : "Авто-сбор строк: ВЫКЛ (макс. FPS)", _btnStyle, GUILayout.Height(28)))
            {
                Plugin.Config.AutoCollect = !Plugin.Config.AutoCollect;
                if (Plugin.Config.AutoCollect) Plugin.LastNewStringUtc = DateTime.UtcNow;
                Plugin.SaveConfig();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Plugin.Config.DebugHighlight ? "Подсветка: ВКЛ" : "Подсветка: ВЫКЛ", _btnStyle, GUILayout.Height(28)))
            {
                Plugin.Config.DebugHighlight = !Plugin.Config.DebugHighlight;
                Plugin.SaveConfig();
                Plugin.RefreshActiveScene();
            }
            if (GUILayout.Button(Plugin.Config.AutoFitLongText ? "Auto-Fit: ВКЛ" : "Auto-Fit: ВЫКЛ", _btnStyle, GUILayout.Height(28)))
            {
                Plugin.Config.AutoFitLongText = !Plugin.Config.AutoFitLongText;
                Plugin.SaveConfig();
            }
            GUILayout.EndHorizontal();

            if (GUILayout.Button(Plugin.Config.AutoUpdateDict ? "OTA-обновление словарей: ВКЛ" : "OTA-обновление: ВЫКЛ (оффлайн)", _btnStyle, GUILayout.Height(28)))
            {
                Plugin.Config.AutoUpdateDict = !Plugin.Config.AutoUpdateDict;
                Plugin.SaveConfig();
            }

            GUILayout.Space(4);
            GUILayout.Label($"Шрифт кириллицы: {Plugin.Config.FontName}");
            GUILayout.BeginHorizontal();
            foreach (var font in FontLoader.AvailableFonts)
            {
                if (GUILayout.Button(font, font == Plugin.Config.FontName ? _accentBtnStyle : _btnStyle, GUILayout.Height(24)))
                {
                    Plugin.Config.FontName = font;
                    Plugin.SaveConfig();
                    FontLoader.EnsureFont(font);
                    Plugin.RefreshActiveScene();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Hot Reload", _btnStyle, GUILayout.Height(28)))
            {
                Plugin.FlushUntranslatedNow();
                Plugin.LoadAll();
                Plugin.RefreshActiveScene();
            }
            if (GUILayout.Button("Сканировать", _btnStyle, GUILayout.Height(28)))
                Plugin.RefreshActiveScene();
            if (GUILayout.Button("Сохранить новые", _btnStyle, GUILayout.Height(28)))
                Plugin.FlushUntranslatedNow();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            GUILayout.Label("F8 — меню  |  F9 — быстрый RU/EN  |  Словарь v" + Plugin.Config.DictVersion);
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void InitStyles()
        {
            if (_bgStyle != null) return;
            _bgStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 12, 12) };
            _bgStyle.normal.background = MakeTex(2, 2, new Color(0.08f, 0.08f, 0.09f, 0.95f));

            _headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            _headerStyle.normal.textColor = new Color(0.92f, 0.72f, 0.25f);

            _warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold };
            _warnStyle.normal.textColor = new Color(1.0f, 0.45f, 0.35f);

            _btnStyle = new GUIStyle(GUI.skin.button) { fontSize = 12 };
            _btnStyle.normal.background = MakeTex(2, 2, new Color(0.18f, 0.18f, 0.20f, 1f));
            _btnStyle.hover.background = MakeTex(2, 2, new Color(0.28f, 0.28f, 0.31f, 1f));
            _btnStyle.normal.textColor = Color.white;

            _accentBtnStyle = new GUIStyle(_btnStyle) { fontStyle = FontStyle.Bold };
            _accentBtnStyle.normal.background = MakeTex(2, 2, new Color(0.80f, 0.60f, 0.18f, 1f));
            _accentBtnStyle.hover.background = MakeTex(2, 2, new Color(0.92f, 0.70f, 0.22f, 1f));
            _accentBtnStyle.normal.textColor = Color.black;

            _barBgStyle = new GUIStyle(GUI.skin.box);
            _barBgStyle.normal.background = MakeTex(2, 2, new Color(0.15f, 0.15f, 0.17f, 1f));
            _barFillStyle = new GUIStyle(GUI.skin.box);
            _barFillStyle.normal.background = MakeTex(2, 2, new Color(0.85f, 0.65f, 0.20f, 1f));
        }

        private static Texture2D MakeTex(int w, int h, Color col)
        {
            var tex = new Texture2D(w, h);
            var pix = new Color[w * h];
            for (int i = 0; i < pix.Length; i++) pix[i] = col;
            tex.SetPixels(pix);
            tex.Apply();
            return tex;
        }
    }
}
