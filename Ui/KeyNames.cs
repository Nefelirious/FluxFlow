namespace FluxFlow;

/// <summary>
/// Turns the page's key names (the browser's KeyboardEvent.code, like "KeyQ") into the Windows virtual-key numbers
/// that settings save, and turns saved numbers back into short readable labels.
/// </summary>
static class KeyNames
{
    static readonly Dictionary<string, int> CodeToVk = new();
    static readonly Dictionary<int, string> VkToLabel = new();

    static void Add(string code, int vk, string label)
    {
        CodeToVk[code] = vk;
        VkToLabel.TryAdd(vk, label); // left and right twins share one number; the first label wins
    }

    static KeyNames()
    {
        for (int i = 0; i < 26; i++) Add("Key" + (char)('A' + i), 0x41 + i, ((char)('A' + i)).ToString());
        for (int i = 0; i < 10; i++) Add("Digit" + i, 0x30 + i, i.ToString());
        for (int i = 0; i < 10; i++) Add("Numpad" + i, 0x60 + i, "Num " + i);
        Add("NumpadMultiply", 0x6A, "Num *");
        Add("NumpadAdd", 0x6B, "Num +");
        Add("NumpadSubtract", 0x6D, "Num -");
        Add("NumpadDecimal", 0x6E, "Num .");
        Add("NumpadDivide", 0x6F, "Num /");
        for (int i = 1; i <= 24; i++) Add("F" + i, 0x6F + i, "F" + i);

        Add("Space", 0x20, "Space");
        Add("Tab", 0x09, "Tab");
        Add("Enter", 0x0D, "Enter");
        Add("Backspace", 0x08, "Backspace");
        Add("CapsLock", 0x14, "Caps Lock");
        Add("ShiftLeft", 0x10, "Shift"); Add("ShiftRight", 0x10, "Shift");
        Add("ControlLeft", 0x11, "Ctrl"); Add("ControlRight", 0x11, "Ctrl");
        Add("AltLeft", 0x12, "Alt"); Add("AltRight", 0x12, "Alt");
        Add("PageUp", 0x21, "Page Up");
        Add("PageDown", 0x22, "Page Down");
        Add("End", 0x23, "End");
        Add("Home", 0x24, "Home");
        Add("ArrowLeft", 0x25, "Left");
        Add("ArrowUp", 0x26, "Up");
        Add("ArrowRight", 0x27, "Right");
        Add("ArrowDown", 0x28, "Down");
        Add("Insert", 0x2D, "Insert");
        Add("Delete", 0x2E, "Delete");

        Add("Semicolon", 0xBA, ";");
        Add("Equal", 0xBB, "=");
        Add("Comma", 0xBC, ",");
        Add("Minus", 0xBD, "-");
        Add("Period", 0xBE, ".");
        Add("Slash", 0xBF, "/");
        Add("Backquote", 0xC0, "`");
        Add("BracketLeft", 0xDB, "[");
        Add("Backslash", 0xDC, "\\");
        Add("BracketRight", 0xDD, "]");
        Add("Quote", 0xDE, "'");
    }

    /// <summary>The Windows key number for a browser key code; false for Escape and anything we don't bind.</summary>
    public static bool TryParseCode(string code, out int vk)
    {
        vk = 0;
        return code != null && CodeToVk.TryGetValue(code, out vk);
    }

    /// <summary>A short readable name for a saved key number (0 is "None"; unknown numbers show as hex).</summary>
    public static string Label(int vk)
    {
        if (vk == 0) return "None";
        return VkToLabel.TryGetValue(vk, out var label) ? label : "Key 0x" + vk.ToString("X2");
    }
}
