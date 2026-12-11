using System;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// A plugin-side key combination for the chat newline key (for example
    /// Ctrl+Enter). The game's own rebinding page cannot bind pure modifier
    /// combinations, so this key is detected directly from Unity input instead
    /// of being a Rewired action.
    ///
    /// Syntax: "Ctrl+Enter", "Shift+Enter", "Alt+Enter", "Ctrl+Shift+Enter" or
    /// a single key name such as "KeypadEnter". Modifier names are
    /// Ctrl/Control, Shift and Alt; the last token is a Unity KeyCode name.
    /// </summary>
    internal sealed class HotkeyCombo
    {
        public KeyCode Key = KeyCode.None;
        public bool Ctrl;
        public bool Shift;
        public bool Alt;

        public bool IsValid
        {
            get { return Key != KeyCode.None; }
        }

        /// <summary>True on the frame the main key goes down with the requested modifiers.</summary>
        public bool IsPressed()
        {
            return IsValid && Input.GetKeyDown(Key) && ModifiersMatch();
        }

        /// <summary>True while the main key is held with the requested modifiers.</summary>
        public bool IsHeld()
        {
            return IsValid && Input.GetKey(Key) && ModifiersMatch();
        }

        public bool ModifiersMatch()
        {
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            if (Ctrl != ctrl || Shift != shift || Alt != alt)
            {
                return false;
            }

            return true;
        }

        public static HotkeyCombo Parse(string text)
        {
            var combo = new HotkeyCombo();
            if (string.IsNullOrWhiteSpace(text))
            {
                return combo;
            }

            var parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0)
                {
                    continue;
                }

                switch (part.ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        combo.Ctrl = true;
                        continue;
                    case "shift":
                        combo.Shift = true;
                        continue;
                    case "alt":
                        combo.Alt = true;
                        continue;
                }

                // "Enter" is not a Unity KeyCode (the main keyboard key is
                // Return); accept it as a friendly alias.
                if (string.Equals(part, "enter", StringComparison.OrdinalIgnoreCase))
                {
                    combo.Key = KeyCode.Return;
                    continue;
                }

                try
                {
                    combo.Key = (KeyCode)Enum.Parse(typeof(KeyCode), part, true);
                }
                catch
                {
                    combo.Key = KeyCode.None;
                }
            }

            // A bare main-Enter "newline key" would make Enter stop sending;
            // the newline key must use a modifier for Return (Ctrl+Enter,
            // Shift+Enter, ...). KeypadEnter is a different key and stays valid.
            if (combo.Key == KeyCode.Return && !combo.Ctrl && !combo.Shift && !combo.Alt)
            {
                combo.Key = KeyCode.None;
            }

            return combo;
        }

        public override string ToString()
        {
            var text = string.Empty;
            if (Ctrl)
            {
                text += "Ctrl+";
            }

            if (Shift)
            {
                text += "Shift+";
            }

            if (Alt)
            {
                text += "Alt+";
            }

            return text + Key;
        }
    }
}
