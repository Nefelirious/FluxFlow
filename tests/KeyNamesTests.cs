using FluxFlow;

namespace FluxFlow.Tests;

static class KeyNamesTests
{
    public static void Run()
    {
        T.Check(KeyNames.TryParseCode("KeyQ", out int q) && q == 0x51 && KeyNames.Label(q) == "Q", "Q");
        T.Check(KeyNames.TryParseCode("Digit1", out int d) && d == 0x31 && KeyNames.Label(d) == "1", "1");
        T.Check(KeyNames.TryParseCode("F5", out int f) && f == 0x74 && KeyNames.Label(f) == "F5", "F5");
        T.Check(KeyNames.TryParseCode("ShiftRight", out int sh) && sh == 0x10 && KeyNames.Label(sh) == "Shift", "either Shift is Shift (as V1.5 saved it)");
        T.Check(KeyNames.TryParseCode("Backquote", out int bq) && bq == 0xC0 && KeyNames.Label(bq) == "`", "backquote");
        T.Check(!KeyNames.TryParseCode("Escape", out _) && !KeyNames.TryParseCode("", out _) && !KeyNames.TryParseCode("MediaPlay", out _), "Escape and unknown codes are refused");
        T.Check(KeyNames.Label(0x20) == "Space" && KeyNames.Label(0) == "None" && KeyNames.Label(0xE7) == "Key 0xE7", "labels");
        foreach (string code in new[] { "KeyA", "KeyZ", "Digit0", "Numpad7", "F12", "F24", "Space", "Enter", "ArrowDown", "Quote" })
            T.Check(KeyNames.TryParseCode(code, out int vk) && KeyNames.Label(vk) != "Key 0x" + vk.ToString("X2"), $"{code} has a real label");
    }
}
