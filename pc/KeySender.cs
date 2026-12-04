using System.Runtime.InteropServices;

namespace PowerClick;

/// <summary>
/// Sendet Tastendrücke an das Fenster im Vordergrund – dieselben Tasten wie ein
/// handelsüblicher Presenter. Funktioniert mit PowerPoint, Google Slides, PDF-Viewern,
/// LibreOffice Impress usw.
/// </summary>
internal static class KeySender
{
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_ESCAPE = 0x1B;
    private const ushort VK_PRIOR = 0x21; // Bild ↑
    private const ushort VK_NEXT = 0x22;  // Bild ↓
    private const ushort VK_B = 0x42;
    private const ushort VK_W = 0x57;
    private const ushort VK_F5 = 0x74;

    public static void Send(string command)
    {
        switch (command)
        {
            case "next": Tap(VK_NEXT); break;
            case "prev": Tap(VK_PRIOR); break;
            case "start": Tap(VK_F5); break;
            case "resume": Tap(VK_F5, shift: true); break;
            case "end": Tap(VK_ESCAPE); break;
            case "black": Tap(VK_B); break;
            case "white": Tap(VK_W); break;
        }
    }

    private static void Tap(ushort vk, bool shift = false)
    {
        var inputs = new List<INPUT>(4);
        if (shift) inputs.Add(Key(VK_SHIFT, up: false));
        inputs.Add(Key(vk, up: false));
        inputs.Add(Key(vk, up: true));
        if (shift) inputs.Add(Key(VK_SHIFT, up: true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort vk, bool up)
    {
        uint flags = up ? KEYEVENTF_KEYUP : 0;
        if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                },
            },
        };
    }

    // Bild↑/↓, Ende, Pos1, Pfeiltasten, Einfg, Entf
    private static bool IsExtendedKey(ushort vk) => vk is (>= 0x21 and <= 0x28) or 0x2D or 0x2E;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MAPVK_VK_TO_VSC = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);
}
