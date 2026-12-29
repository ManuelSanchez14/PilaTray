using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public enum DevKind { Headset, Mouse, Controller, Other }

public class BatteryInfo
{
    public string Name;
    public DevKind Kind;
    public int Percent = -1;          // -1 = desconocido
    public bool Charging;
    public bool Connected = true;
    public string Extra;              // texto adicional (p. ej. batería de repuesto)
}

public static class Devices
{
    public static List<BatteryInfo> ReadAll()
    {
        var all = new List<BatteryInfo>();
        try { all.AddRange(SteelSeries()); } catch { }
        try { all.AddRange(Razer()); } catch { }
        try { all.AddRange(Bluetooth()); } catch { }
        return all;
    }

    // ---------- SteelSeries Arctis Nova Pro Wireless (base 2.4 GHz) ----------
    static readonly ushort[] NovaProPids = { 0x12E0, 0x12E5 };

    static IEnumerable<BatteryInfo> SteelSeries()
    {
        var res = new List<BatteryInfo>();
        foreach (var d in Hid.Enumerate(0x1038))
        {
            if (Array.IndexOf(NovaProPids, d.Pid) < 0 || d.UsagePage != 0xFFC0 || d.OutLen < 2) continue;
            byte[] r = null;
            for (int i = 0; i < 2 && r == null; i++)
            {
                try { r = Hid.WriteRead(d, new byte[] { 0x06, 0xB0 }, b => b.Length > 15 && b[0] == 0x06 && b[1] == 0xB0, 1000); }
                catch { }
            }
            var info = new BatteryInfo { Name = "Arctis Nova Pro Wireless", Kind = DevKind.Headset };
            if (r == null) { info.Connected = false; res.Add(info); continue; }
            // r[6] = batería del casco (0-8), r[7] = batería de repuesto en la base (0-8), r[15] = estado
            int status = r[15];
            info.Connected = status != 0x01;
            info.Charging = status == 0x02;
            info.Percent = Math.Min(8, (int)r[6]) * 100 / 8;
            info.Extra = "Repuesto en la base: " + (Math.Min(8, (int)r[7]) * 100 / 8) + "%";
            res.Add(info);
            break;
        }
        return res;
    }

    // ---------- Razer (protocolo de informes de 90 bytes) ----------
    static IEnumerable<BatteryInfo> Razer()
    {
        var res = new List<BatteryInfo>();
        var seen = new HashSet<ushort>();
        foreach (var d in Hid.Enumerate(0x1532))
        {
            if (d.FeatLen != 91 || seen.Contains(d.Pid)) continue;
            byte[] bat = RazerCmd(d, 0x07, 0x80);
            if (bat == null) continue;
            if (bat[1] == 0x05) continue; // orden no soportada: dispositivo Razer sin batería
            seen.Add(d.Pid);
            string name = Hid.ProductName(d) ?? ("Razer " + d.Pid.ToString("X4"));
            var kind = GuessKind(name);
            var info = new BatteryInfo { Name = name, Kind = kind == DevKind.Other && d.UsagePage == 1 && d.Usage == 2 ? DevKind.Mouse : kind };
            if (bat[1] != 0x02) { info.Connected = false; res.Add(info); continue; } // ratón dormido o apagado
            info.Percent = (int)Math.Round(bat[10] * 100.0 / 255.0);
            byte[] chg = RazerCmd(d, 0x07, 0x84);
            info.Charging = chg != null && chg[1] == 0x02 && chg[10] == 1;
            res.Add(info);
        }
        return res;
    }

    static byte[] RazerCmd(HidDev d, byte cls, byte id)
    {
        using (var h = Hid.Open(d.Path, false))
        {
            if (h.IsInvalid) return null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var r = new byte[91];               // [0]=report id
                r[2] = 0x1F; r[6] = 0x02; r[7] = cls; r[8] = id;
                byte crc = 0; for (int i = 3; i < 89; i++) crc ^= r[i]; r[89] = crc;
                if (!Hid.HidD_SetFeature(h, r, 91)) return null;
                Thread.Sleep(50 + attempt * 50);
                var resp = new byte[91];
                if (!Hid.HidD_GetFeature(h, resp, 91)) return null;
                if (resp[1] == 0x01) continue;      // ocupado: reintentar
                if (resp[7] != cls || resp[8] != id) continue;
                return resp;
            }
        }
        return null;
    }

    // ---------- Bluetooth (lo que Windows ya conoce: mando Xbox, auriculares BT, etc.) ----------
    [StructLayout(LayoutKind.Sequential)] struct DEVPROPKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(IntPtr g, string e, IntPtr w, int f);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref SP_DEVINFO_DATA d);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref SP_DEVINFO_DATA d, ref DEVPROPKEY k, out uint type, byte[] buf, int size, out int req, int flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Child(out uint child, uint dev, int flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Sibling(out uint sib, uint dev, int flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint dev, int flags);

    static DEVPROPKEY Key(string g, uint pid) { return new DEVPROPKEY { fmtid = new Guid(g), pid = pid }; }

    static byte[] Prop(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY k, byte[] buf)
    {
        uint type; int req;
        return SetupDiGetDevicePropertyW(set, ref d, ref k, out type, buf, buf.Length, out req, 0) ? buf : null;
    }

    static IEnumerable<BatteryInfo> Bluetooth()
    {
        var res = new List<BatteryInfo>();
        var batKey = Key("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
        var nameKey = Key("a45c254e-df1c-4efd-8020-67d146a850e0", 14);   // DEVPKEY_Device_FriendlyName
        var descKey = Key("a45c254e-df1c-4efd-8020-67d146a850e0", 2);    // DEVPKEY_Device_DeviceDesc
        var one = new byte[1];   // se reutiliza: se consultan cientos de dispositivos
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, 0x2 | 0x4); // PRESENT | ALLCLASSES
        try
        {
            var d = new SP_DEVINFO_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                var b = Prop(set, ref d, batKey, one);
                if (b == null || b[0] > 100) continue;
                var n = Prop(set, ref d, nameKey, new byte[1024]) ?? Prop(set, ref d, descKey, new byte[1024]);
                string name = n == null ? "Dispositivo Bluetooth" : Encoding.Unicode.GetString(n).Split('\0')[0];
                var info = new BatteryInfo { Name = name, Percent = b[0], Kind = GuessKind(name), Connected = HasLiveChild(d.DevInst) };
                res.Add(info);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    // Un dispositivo BLE emparejado sigue "presente" aunque esté apagado; sus servicios hijos sólo arrancan si está conectado.
    static bool HasLiveChild(uint dev)
    {
        uint c;
        if (CM_Get_Child(out c, dev, 0) != 0) return false;
        do
        {
            uint st, pr;
            if (CM_Get_DevNode_Status(out st, out pr, c, 0) == 0 && (st & 0x8) != 0) return true; // DN_STARTED
        } while (CM_Get_Sibling(out c, c, 0) == 0);
        return false;
    }

    static DevKind GuessKind(string n)
    {
        string s = n.ToLowerInvariant();
        if (s.Contains("controller") || s.Contains("mando") || s.Contains("gamepad") || s.Contains("dualsense") || s.Contains("dualshock")) return DevKind.Controller;
        if (s.Contains("mouse") || s.Contains("ratón") || s.Contains("raton")) return DevKind.Mouse;
        if (s.Contains("head") || s.Contains("buds") || s.Contains("auric") || s.Contains("airpods") || s.Contains("wh-") || s.Contains("wf-")) return DevKind.Headset;
        return DevKind.Other;
    }
}
