using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace PetitPlanetMap
{
    public static class HotkeyUtil
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public static bool TryParse(string text, out uint modifiers, out uint vk, out string error)
        {
            modifiers = 0;
            vk = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { error = "空"; return false; }
            var parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) { error = "格式错误"; return false; }
            string keyPart = parts[parts.Length - 1].Trim();
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string m = parts[i].Trim().ToLowerInvariant();
                if (m == "ctrl" || m == "control") modifiers |= MOD_CONTROL;
                else if (m == "shift") modifiers |= MOD_SHIFT;
                else if (m == "alt") modifiers |= MOD_ALT;
                else if (m == "win" || m == "windows") modifiers |= MOD_WIN;
                else { error = "未知修饰键"; return false; }
            }
            if (keyPart.Length == 1)
            {
                char c = char.ToUpperInvariant(keyPart[0]);
                if (c >= 'A' && c <= 'Z') { vk = (uint)c; }
                else if (c >= '0' && c <= '9') { vk = (uint)c; }
                else { error = "不支持的按键"; return false; }
                if (modifiers == 0) { error = "字母和数字需要搭配修饰键"; return false; }
                return true;
            }
            if (keyPart.Length >= 2 && (keyPart[0] == 'F' || keyPart[0] == 'f'))
            {
                if (int.TryParse(keyPart.Substring(1), out int n) && n >= 1 && n <= 12)
                {
                    vk = (uint)(0x70 + (n - 1));
                    return true;
                }
            }
            error = "不支持的按键";
            return false;
        }

        public static bool TryFromKey(ModifierKeys mods, Key key, out string combo, out string error, out bool clear)
        {
            combo = null;
            error = null;
            clear = false;
            if (key == Key.Escape) return false;
            if (key == Key.Back)
            {
                clear = true;
                return true;
            }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LeftAlt || key == Key.RightAlt || key == Key.LWin || key == Key.RWin ||
                key == Key.System || key == Key.None)
            {
                return false;
            }
            string name = null;
            if (key >= Key.F1 && key <= Key.F12)
            {
                name = "F" + (key - Key.F1 + 1);
            }
            else if (key >= Key.A && key <= Key.Z)
            {
                name = key.ToString();
            }
            else if (key >= Key.D0 && key <= Key.D9)
            {
                name = ((char)('0' + (key - Key.D0))).ToString();
            }
            else if (key >= Key.NumPad0 && key <= Key.NumPad9)
            {
                name = ((char)('0' + (key - Key.NumPad0))).ToString();
            }
            else
            {
                error = "仅支持字母、数字与 F1–F12";
                return false;
            }
            uint modsRaw = 0;
            var list = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) { modsRaw |= MOD_CONTROL; list.Add("Ctrl"); }
            if ((mods & ModifierKeys.Alt) != 0) { modsRaw |= MOD_ALT; list.Add("Alt"); }
            if ((mods & ModifierKeys.Shift) != 0) { modsRaw |= MOD_SHIFT; list.Add("Shift"); }
            if ((mods & ModifierKeys.Windows) != 0) { modsRaw |= MOD_WIN; list.Add("Win"); }
            bool isLetterOrDigit = (key >= Key.A && key <= Key.Z) || (key >= Key.D0 && key <= Key.D9) || (key >= Key.NumPad0 && key <= Key.NumPad9);
            if (isLetterOrDigit && modsRaw == 0)
            {
                error = "字母和数字需要搭配 Ctrl / Alt / Shift";
                return false;
            }
            list.Add(name);
            combo = string.Join("+", list);
            return true;
        }
    }
}
