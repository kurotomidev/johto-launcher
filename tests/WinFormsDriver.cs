using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// Manejo de una ventana Windows Forms de otro proceso mediante mensajes Win32.
// Identifica los controles por su propiedad Name (mensaje registrado WM_GETCONTROLNAME de WinForms).
public static class WinFormsDriver
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr size, uint type, uint prot);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] buf, UIntPtr size, out UIntPtr read);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    delegate bool EnumProc(IntPtr h, IntPtr l);

    static readonly uint WM_GETCONTROLNAME = RegisterWindowMessage("WM_GETCONTROLNAME");
    const uint WM_SETTEXT = 0x000C, WM_GETTEXT = 0x000D, WM_GETTEXTLENGTH = 0x000E, WM_COMMAND = 0x0111;
    const uint BM_CLICK = 0x00F5, CB_SETCURSEL = 0x014E, CB_GETCOUNT = 0x0146;

    public static IntPtr[] TopWindows(int pid)
    {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list.ToArray();
    }

    public static IntPtr[] Children(IntPtr parent)
    {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, (h, l) => { list.Add(h); return true; }, IntPtr.Zero);
        return list.ToArray();
    }

    public static string ControlName(IntPtr hwnd)
    {
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        var proc = OpenProcess(0x0008 | 0x0010 | 0x0020 | 0x0400, false, pid); // VM_OPERATION|VM_READ|VM_WRITE|QUERY_INFORMATION
        if (proc == IntPtr.Zero) return null;
        const int size = 1024;
        var mem = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)size, 0x1000 | 0x2000, 0x04);
        try
        {
            var len = (int)SendMessage(hwnd, WM_GETCONTROLNAME, (IntPtr)size, mem);
            if (len <= 0) return null;
            var buf = new byte[size];
            UIntPtr read;
            ReadProcessMemory(proc, mem, buf, (UIntPtr)size, out read);
            return Encoding.Unicode.GetString(buf, 0, Math.Min(len * 2, size)).TrimEnd('\0');
        }
        finally
        {
            VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000);
            CloseHandle(proc);
        }
    }

    public static IntPtr Find(IntPtr top, string name)
    {
        foreach (var h in Children(top))
            if (IsWindowVisible(h) && ControlName(h) == name) return h;
        return IntPtr.Zero;
    }

    public static IntPtr FindByCtrlId(IntPtr top, int id, string classPrefix)
    {
        foreach (var h in Children(top))
            if (GetDlgCtrlID(h) == id && (classPrefix == null || ClassName(h).StartsWith(classPrefix))) return h;
        return IntPtr.Zero;
    }

    public static string ClassName(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }

    public static string GetText(IntPtr h)
    {
        var len = (int)SendMessage(h, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero);
        var sb = new StringBuilder(len + 2);
        SendMessage(h, WM_GETTEXT, (IntPtr)(len + 1), sb);
        return sb.ToString();
    }

    public static void SetText(IntPtr h, string text) { SendMessage(h, WM_SETTEXT, IntPtr.Zero, text); }

    /// <summary>Pulsa un botón sin esperar (el clic puede abrir un diálogo modal).</summary>
    public static void Click(IntPtr button)
    {
        // BN_CLICKED (0) al padre: WinForms lo refleja al botón y ejecuta OnClick.
        var id = GetDlgCtrlID(button);
        PostMessage(GetParent(button), WM_COMMAND, (IntPtr)(id & 0xFFFF), button);
    }

    public static void ClickNative(IntPtr button) { PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero); }

    public static int ComboCount(IntPtr combo) { return (int)SendMessage(combo, CB_GETCOUNT, IntPtr.Zero, IntPtr.Zero); }

    public static void ComboSelect(IntPtr combo, int index)
    {
        SendMessage(combo, CB_SETCURSEL, (IntPtr)index, IntPtr.Zero);
        var id = GetDlgCtrlID(combo);
        SendMessage(GetParent(combo), WM_COMMAND, (IntPtr)((1 << 16) | (id & 0xFFFF)), combo); // CBN_SELCHANGE
    }
}
