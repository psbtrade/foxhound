// The launcher: one window for everything a player sets before the title starts.
//
//  - asks once for the folder of the player's own copy of the title (a folder is enough: the
//    executable in it is found);
//  - settings: resolution and console profile, DLSS, frame generation, display mode, the card's
//    memory limit, texture loading, frame-rate target, priority, log, further switches;
//  - before the title starts, behind a loading screen: the title's shaders are translated (once
//    per build of the layer and set of switches) and the pipelines earlier runs asked for are
//    compiled, with the very switches of the run;
//  - starts the title, makes its window what "Display" says, and stays in the background:
//    F1 while playing opens the settings (each marked "at once" or "after restart"), with
//    "Restart the game" and "Quit the game";
//  - makes a desktop shortcut on the first start.
//
// It only starts victory.exe (beside it) with environment switches; nothing of the title is in
// it. Settings: %LOCALAPPDATA%\foxhound\launcher.ini. Logs: %LOCALAPPDATA%\foxhound\logs.
//
// Built by scripts\build-launcher.ps1 with the C# compiler of the .NET Framework that every
// Windows 10/11 has (C# 5: no newer syntax here).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("VI Adaptive Engine")]
[assembly: AssemblyProduct("VI Adaptive Engine")]
[assembly: AssemblyDescription("Settings and start for the foxhound layer")]
[assembly: AssemblyCompany("readmet3xt-lab")]
[assembly: AssemblyCopyright("GPL-3.0-or-later")]
[assembly: AssemblyVersion("0.9.0.0")]
[assembly: AssemblyFileVersion("0.9.0.0")]

namespace Foxhound
{
    // The launcher reads no keys, changes no other program's window and starts no system tools: the
    // game's own window tells it of F1 and F2 (VICTORY_LAUNCHER_KEYS) and takes its display mode itself
    // (VICTORY_DISPLAY). Those things, done from outside the game, made antivirus programs flag it.
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dxgi.dll")] public static extern int CreateDXGIFactory1([In] ref Guid iid, out IDxgiFactory1 factory);
    }

    // DXGI's list of graphics adapters (only the calls the card choice makes; the others hold their
    // places in the interfaces' tables).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("29038f61-3839-4626-91fd-086879011a05")]
    interface IDxgiAdapter1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 desc);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
    interface IDxgiFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IDxgiAdapter1 adapter);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkObject { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    // launcher.ini: key=value lines; in a value a line break is written as \n, a backslash as two.
    class Store
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "foxhound");
        public static readonly string LogDir = Path.Combine(Dir, "logs");
        readonly Dictionary<string, string> values = new Dictionary<string, string>();
        static string File_ { get { return Path.Combine(Dir, "launcher.ini"); } }

        public static Store Load()
        {
            Store s = new Store();
            try
            {
                foreach (string line in File.ReadAllLines(File_, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) s.values[line.Substring(0, eq)] = Unescape(line.Substring(eq + 1));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        // \\ is a backslash, \n a line break (a path may hold "\n" itself).
        static string Unescape(string v)
        {
            StringBuilder b = new StringBuilder(v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] == '\\' && i + 1 < v.Length) { i++; b.Append(v[i] == 'n' ? '\n' : v[i]); }
                else b.Append(v[i]);
            }
            return b.ToString();
        }

        public string Get(string key, string otherwise)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : otherwise;
        }

        public bool Has(string key) { return values.ContainsKey(key); }

        public void Set(string key, string value) { values[key] = value ?? ""; }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> p in values) lines.Add(p.Key + "=" + p.Value.Replace("\r", "").Replace("\\", "\\\\").Replace("\n", "\\n"));
                lines.Sort(StringComparer.Ordinal);
                File.WriteAllLines(File_, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Whether Windows can give programs the memory the game needs: RAM and page file together (the
    // commit limit). While the game runs the test PC commits about 48 GB in all (31 GB of RAM, the rest
    // in its page file); past the limit allocations fail and the title stops ("Failed to allocate ...").
    // A page file whose size Windows manages grows as needed: no warning then.
    // Windows 10's own Direct3D 12 refuses the root signatures every translated shader uses (descriptor
    // heaps indexed directly); victory.exe then loads Microsoft's newer runtime (the D3D12 Agility SDK)
    // from a D3D12 folder beside it (apps\victory\src\agility.rs). `victory get-d3d12` fetches it.
    static class D3d12Check
    {
        static bool Windows10()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    return k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber", "")), out build) && build < 22000;
                }
            }
            catch (Exception) { return false; }
        }

        // True on Windows 10 while D3D12\D3D12Core.dll is not beside victory.exe.
        public static bool Missing(string here)
        {
            return Windows10() && !File.Exists(Path.Combine(Path.Combine(here, "D3D12"), "D3D12Core.dll"));
        }

        public const string Question =
            "This is Windows 10. Its own Direct3D 12 refuses the root signatures the game's translated shaders need, and the game would stop at the start.\n\n" +
            "Microsoft's newer runtime (the D3D12 Agility SDK, D3D12Core.dll) takes them. Download it now from nuget.org (about 20 MB, once)?\n\n" +
            "It goes into the D3D12 folder beside victory.exe and is kept only when Microsoft signed it. It is Microsoft's, under Microsoft's licence (saved beside it).";
    }

    static class MemoryCheck
    {
        [StructLayout(LayoutKind.Sequential)]
        class Status
        {
            public uint Length = 64;
            public uint Load;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }

        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] Status s);

        // RAM and page file at least, in GB.
        const double Needed = 52;

        // The PC's RAM in GB (0: not known).
        public static double RamGb()
        {
            Status s = new Status();
            return GlobalMemoryStatusEx(s) ? s.TotalPhys / 1073741824.0 : 0;
        }

        // Conservative preparation worker counts, based on currently available memory.
        // Leave CPU and commit headroom for Windows and the display driver.
        public static int PreparationJobs(bool pipelines)
        {
            int cores = Environment.ProcessorCount;
            Status s = new Status();
            int cpuLimit = pipelines ? Math.Max(1, cores / 3) : Math.Max(1, cores / 2);
            if (!GlobalMemoryStatusEx(s)) return Math.Min(cpuLimit, 2);
            double available = Math.Min(s.AvailPhys, s.AvailPageFile) / 1073741824.0;
            int byMemory = Math.Max(1, (int)Math.Floor((available - 4.0) / (pipelines ? 2.5 : 1.5)));
            int cap = s.TotalPhys <= 32UL * 1073741824UL ? (pipelines ? 4 : 8) : (pipelines ? 8 : 16);
            return Math.Max(1, Math.Min(cap, Math.Min(cpuLimit, byMemory)));
        }

        // Null when there is enough, else the warning's text.
        public static string Warning()
        {
            Status s = new Status();
            if (!GlobalMemoryStatusEx(s)) return null;
            double ram = s.TotalPhys / 1073741824.0;
            double most = MostPageFileGb();
            if (most < 0) return ManagedWarning(s, ram);
            if (ram + most >= Needed) return null;
            string file = most == 0 ? "no page file" : string.Format("a page file of at most {0:0} GB", most);
            return string.Format(
                "Windows can give programs at most {0:0} GB of memory on this PC: {1:0} GB of RAM and {2}.\n\n" +
                "While the game runs, the test PC uses about 48 GB of it. When Windows runs out, the game stops, often with \"Failed to allocate\".\n\n" +
                "Fix: Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change. Tick \"Automatically manage paging file size for all drives\" (or set a maximum of at least {3:0} MB), then restart Windows.\n\n" +
                "Play anyway?",
                ram + most, ram, file, Math.Ceiling(Needed - ram) * 1024);
        }

        // For a page file whose size Windows manages: null when it can grow far enough, else the
        // warning's text. Windows grows such a file only as far as the drive's free space and its own
        // cap (three times the RAM or 4 GB, at most an eighth of the drive) let it. Issue #9: a PC with
        // 32 GB of RAM stood at a limit of 35 GB, 3.3 GB of it left, when the title stopped with
        // "Failed to allocate upload buffer" as its world loaded.
        static string ManagedWarning(Status s, double ram)
        {
            // (The commit limit less the RAM: the page files' present size.)
            return ManagedWarning(PagingFiles(), ram, Math.Max(0, (s.TotalPageFile - s.TotalPhys) / 1073741824.0), DriveGb);
        }

        // A drive's free space and size in GB, null when they cannot be read.
        static double[] DriveGb(string drive)
        {
            try
            {
                DriveInfo info = new DriveInfo(drive);
                return new double[] { info.AvailableFreeSpace / 1073741824.0, info.TotalSize / 1073741824.0 };
            }
            catch (Exception) { return null; }
        }

        // ManagedWarning for the page file entries `files`, `ram` and `now` GB of RAM and page files,
        // and drives as `readDrive` reads them (free space, size).
        static string ManagedWarning(string[] files, double ram, double now, Func<string, double[]> readDrive)
        {
            if (files == null) return null;
            List<string> drives = new List<string>();
            foreach (string f in files)
            {
                string[] p = f.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                long min = 0, max = 0;
                bool managed = p[0].StartsWith("?") || p.Length < 3
                    || (long.TryParse(p[1], out min) && long.TryParse(p[2], out max) && min == 0 && max == 0);
                if (!managed) return null;                                  // fixed and managed together: not judged
                if (!p[0].StartsWith("?") && (p[0].Length < 2 || p[0][1] != ':')) return null;
                string drive = p[0].StartsWith("?") ? (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") : p[0].Substring(0, 2);
                if (!drives.Contains(drive.ToUpperInvariant())) drives.Add(drive.ToUpperInvariant());
            }
            if (drives.Count == 0) return null;
            double free = 0, cap = 0;
            foreach (string d in drives)
            {
                double[] gb = readDrive(d);
                if (gb == null) return null;
                free += gb[0];
                cap += Math.Min(Math.Max(3 * ram, 4), gb[1] / 8);
            }
            double reach = ram + Math.Min(now + free, cap);
            if (reach >= Needed) return null;
            string where = string.Join(", ", drives.ToArray());
            // (Space freed helps only while Windows' own cap is far enough off.)
            bool byDisk = now + free < cap && ram + cap >= Needed;
            return string.Format(
                "Windows manages the page file's size, but it can grow only so far: Windows can give programs at most about {0:0} GB of memory on this PC ({1:0} GB of RAM, a page file of {2:0} GB now on {3}, {4}).\n\n" +
                "While the game runs, the test PC uses about 48 GB of it. When Windows runs out, the game stops, often with \"Failed to allocate\".\n\n" +
                "Fix: {5}, then restart Windows.\n\n" +
                "Play anyway?",
                reach, ram, now, where,
                byDisk ? string.Format("{0:0} GB free there", free) : string.Format("Windows grows it to at most {0:0} GB there", cap),
                byDisk
                    ? string.Format("free at least {0:0} GB on {1}, or put the page file on a drive with more free space (Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change)", Math.Ceiling(Needed - reach), where)
                    : string.Format("set a page file of a fixed size instead (Start, type \"View advanced system settings\", then Performance: Settings, Advanced, Virtual memory: Change; untick \"Automatically manage\", choose \"Custom size\" with a maximum of at least {0:0} MB)", Math.Ceiling(Needed - ram) * 1024));
        }

        // The registry's page file entries ("path min max" in MB), null when they cannot be read.
        static string[] PagingFiles()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                {
                    return k == null ? null : k.GetValue("PagingFiles") as string[];
                }
            }
            catch (Exception) { return null; }
        }

        // The most the page files may grow to, in GB: -1 when Windows manages a size (it grows as
        // needed, ManagedWarning) or the setting cannot be read.
        static double MostPageFileGb()
        {
            string[] files = PagingFiles();
            if (files == null) return -1;
            double sum = 0;
            foreach (string f in files)
            {
                string[] p = f.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                if (p[0].StartsWith("?") || p.Length < 3) return -1;    // managed by Windows
                long min, max;
                if (!long.TryParse(p[1], out min) || !long.TryParse(p[2], out max)) return -1;
                if (min == 0 && max == 0) return -1;                    // "System managed size"
                sum += max / 1024.0;
            }
            return sum;                                                 // 0: no page file
        }
    }

    // The graphics card a run uses, by the layer's rule: the first hardware adapter whose name holds
    // VICTORY_ADAPTER (a further switch or the environment), else the one with the most memory of its own.
    // The choice is DXGI's: the registry's figure for an integrated GPU can be larger than a graphics
    // card's (issue #14). The size is the registry's for the chosen card where it has one.
    class Card
    {
        public string Name = "";
        public double Gb;   // 0: not found
        public bool Nvidia { get { return Name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0; } }
        // DLSS Multi Frame Generation (3x, 4x): GeForce RTX 50 cards.
        public bool Rtx50 { get { return Nvidia && System.Text.RegularExpressions.Regex.IsMatch(Name, @"RTX\s*50\d\d"); } }
        public bool Amd { get { return Name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || Name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0; } }

        public static Card Detect()
        {
            string named = Environment.GetEnvironmentVariable("VICTORY_ADAPTER") ?? "";
            foreach (string raw in Store.Load().Get("extra", "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.StartsWith("#")) continue;
                string key = line.Substring(0, eq).Trim().ToUpperInvariant();
                if (key == "VICTORY_ADAPTER" || key == "ADAPTER") named = line.Substring(eq + 1).Trim();
            }
            named = named.Trim();
            Card best = new Card();
            try
            {
                Guid iid = typeof(IDxgiFactory1).GUID;
                IDxgiFactory1 factory;
                if (Native.CreateDXGIFactory1(ref iid, out factory) == 0 && factory != null)
                {
                    long most = -1;
                    for (uint i = 0; i < 64; i++)
                    {
                        IDxgiAdapter1 a;
                        if (factory.EnumAdapters1(i, out a) != 0 || a == null) break;
                        DxgiAdapterDesc1 d;
                        int hr = a.GetDesc1(out d);
                        Marshal.ReleaseComObject(a);
                        if (hr != 0 || (d.Flags & 2) != 0) continue;   // 2: the software adapter
                        long own = (long)d.DedicatedVideoMemory.ToUInt64();
                        string name = (d.Description ?? "").Trim();
                        if (named.Length > 0 && name.IndexOf(named, StringComparison.OrdinalIgnoreCase) >= 0) { best.Name = name; best.Gb = own / 1073741824.0; break; }
                        if (own > most) { most = own; best.Name = name; best.Gb = own / 1073741824.0; }
                    }
                    Marshal.ReleaseComObject(factory);
                }
            }
            catch (Exception) { }
            if (best.Name.Length == 0) return FromRegistry(null);
            Card listed = FromRegistry(best.Name);
            if (listed.Gb > 0) best.Gb = listed.Gb;
            return best;
        }

        // The registry's cards: the one named (null: the one with the most memory).
        static Card FromRegistry(string only)
        {
            Card best = new Card();
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return best;
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = cls.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                object size = k.GetValue("HardwareInformation.qwMemorySize");
                                object name = k.GetValue("DriverDesc");
                                if (size == null || name == null) continue;
                                if (only != null && !string.Equals(name.ToString().Trim(), only, StringComparison.OrdinalIgnoreCase)) continue;
                                double gb = Convert.ToInt64(size) / 1073741824.0;
                                if (gb > best.Gb) { best.Gb = gb; best.Name = name.ToString(); }
                            }
                        }
                        catch (Exception) { }   // subkeys this user may not open
                    }
                }
            }
            catch (Exception) { }
            return best;
        }
    }

    class Opt
    {
        public string Key, Label, Otherwise, Hint;
        public string[] Values, Names;
        public bool Live;   // takes effect at once, in a running game
        public Opt(string key, string label, bool live, string otherwise, string[] values, string[] names, string hint)
        {
            Key = key; Label = label; Live = live; Otherwise = otherwise; Values = values; Names = names; Hint = hint;
        }
    }

    static class Settings
    {
        public static Opt[] Options(Card card)
        {
            string cardText = card.Gb > 0 ? string.Format("{0}, {1:0.#} GB", card.Name, card.Gb) : "not found";
            return new Opt[] {
                new Opt("resolution", "Resolution", false, "1440",
                    new string[] { "1080", "1440", "4k" },
                    new string[] { "1080p class: Series S profile (lightest)", "1440p: Series X profile (tested)", "4K: Series X profile" },
                    "The console profile the title is told it runs on, and its output size. Series S: the title's own low-resolution scene (1080p output), the lightest on the card's memory; for cards under 12 GB, with DLSS and Frame Generation as on Series X. 1440p on the Series X profile is the tested choice. 4K is the profile's stock output (scene 1440p unless DLSS sets it)."),
                new Opt("dlss", "DLSS", false, "balanced",
                    new string[] { "off", "dlaa", "quality", "balanced", "performance" },
                    new string[] { "Off (the title's own upscaling)", "DLAA (scene at full size)", "Quality (scene at 67%)", "Balanced (scene at 58%)", "Performance (scene at 50%)" },
                    "NVIDIA RTX cards, both profiles (on Series S it takes the place of the title's own upscaling to 1080p). Needs the folder of NVIDIA's Streamline SDK (set above; NVIDIA's licence does not let it be shipped here). A smaller scene is less work for the card; where the processor is the limit it changes nothing."),
                new Opt("framegen", "Frame Generation", false, "0",
                    card.Rtx50 ? new string[] { "0", "1", "3", "4", "fsr", "lossless" } : new string[] { "0", "1", "fsr", "lossless" },
                    card.Rtx50
                        ? new string[] { "Off", "2x (needs DLSS)", "3x (Multi Frame Generation, untested)", "4x (Multi Frame Generation, untested)", "AMD FSR 3, 2x", "Lossless Scaling (start it yourself)" }
                        : new string[] { "Off", "On (RTX 40 or later, needs DLSS)", "AMD FSR 3, 2x", "Lossless Scaling (start it yourself)" },
                    "DLSS Frame Generation: frames between the title's are made by the card (smoother, not more responsive; best from 30 fps up). Needs DLSS on, hardware-accelerated GPU scheduling in Windows, and full screen (in a window it shows no extra frames). 3x and 4x (RTX 50 only) are DLSS Multi Frame Generation, not tested here. " +
                    "AMD FSR 3: frames between the title's made in the game from its depth and motion vectors, with the picture without the interface (any card; on the Series X profile it needs DLSS upscaling, and choosing it sets DLSS to Balanced). Needs AMD's FidelityFX files (amd_fidelityfx_loader_dx12.dll and amd_fidelityfx_framegeneration_dx12.dll from AMD's FidelityFX SDK, MIT licence) in a fidelityfx folder beside victory.exe. On the development PC: about 27 rendered and 54 shown a second, smoother, but with artefacts where frames differ most at this base rate (rain, hard edges such as binocular and letterbox borders, thin details); with DLSS Quality the whole PC froze after a few minutes of busy play, with Balanced not in 14 minutes. " +
                    "Lossless Scaling: the game is set up for the Lossless Scaling app's frame generation, which you start yourself (LSFG, X2 or Adaptive, then Scale and click the game): borderless full screen, DLSS Frame Generation off, frames shown at the next refresh. It sees the finished picture, so the interface and small bright details can smear, and it shares the card with the game: on the development PC busy scenes fell to 15 rendered and 30 shown a second. This choice sets the game up as in the one session that did not freeze there (a window, DLSS Balanced, 2.5 GB of the card left to the app, our helper threads at normal priority); with DLSS Quality and full screen two sessions froze the whole PC. " +
                    "Experimental: reports of the title stopping at its first loading with DLSS on: with the 60 fps frame rate (RTX 4090, RTX 5070 Ti), and with 30 fps on a PC whose memory for programs (RAM and page file) was nearly used up (RTX 5070, issue #9)."),
                new Opt("display", "Display", false, "fullscreen",
                    new string[] { "fullscreen", "borderless", "windowed" },
                    new string[] { "Fullscreen (borderless, fills the monitor)", "Borderless window", "Window with a title bar (shows fps)" },
                    "How the game's window is shown (the game sets it when it starts). Exclusive fullscreen is not available."),
                new Opt("vram", "VRAM limit", false, "auto",
                    new string[] { "auto", "6", "8", "10", "12", "16", "20", "24" },
                    new string[] { "Auto (what Windows gives; card: " + cardText + ")", "6 GB", "8 GB", "10 GB", "12 GB", "16 GB", "20 GB", "24 GB" },
                    "The most of the card's memory the layer plans with. Auto: the budget Windows reports. A lower limit leaves memory to other programs and keeps a small card from overflowing into the PC's memory (which is slow). The tested setup uses 11.6 GB at 1440p; under 12 GB choose the Series S profile."),
                new Opt("adaptive_streaming", "Streaming adaptatif", false, "0",
                    new string[] { "0", "1" }, new string[] { "Off (reference Foxhound)", "On (Anti-stutter experimental)" },
                    "Experimental: limits speculative texture work when submission and streaming costs are high, and defers optional pipeline compilation under memory pressure. Required work and existing safeguards remain unchanged. Restart to apply; compare the same route with Off and On."),
                new Opt("textures", "Texture loading", false, "auto",
                    new string[] { "auto", "sharp", "ondemand" },
                    new string[] { "Auto (all detail)", "All detail loaded (sharp)", "Detail on demand (less VRAM, blurry or missing textures)" },
                    "All detail loaded: every texture level is put on the card. On demand: levels are loaded as they are needed; less memory, but on a full card textures stay blurry or missing (Series S test at 6 GB, 2026-11-28). Auto: all detail on every card."),
                new Opt("water", "Water", false, "light",
                    new string[] { "light", "nopatches" },
                    new string[] { "With its light (dark patches can show)", "No dark patches (darker water, faster)" },
                    "The water's see-through light is made tile by tile by two of the game's programs whose translation for NVIDIA cards leaves some tiles black: dark patches around people and floating objects. Leaving them out removes every patch and about 15 ms of the card's work a frame in water scenes, and the water looks darker and bluer (no teal glow). A real fix of the translation would bring the light back without the patches."),
                new Opt("ambient", "Dark areas", false, "0.8",
                    new string[] { "0.6", "0.8", "1.0", "1.3", "1.6" },
                    new string[] { "Darker (0.6)", "As tested (0.8)", "Brighter (1.0)", "Bright (1.3)", "Brightest (1.6)" },
                    "Ray tracing is off: an estimate stands in for the light that reaches rooms and shadows indirectly. This is the share of that estimate that is used; a higher value lifts dark rooms and shadows."),
                new Opt("fps", "Frame rate", false, "title",
                    new string[] { "title", "40", "60" },
                    new string[] { "30 fps (the title's own)", "40 fps (experimental)", "60 fps (up to 60; uneven in busy scenes)" },
                    "The rate the title is told to run at (its own setting is 30; its frame time, its limiter and its simulation step follow, so the game is not faster, only smoother). The layer needs about 26 ms a frame in gameplay on the tested PC, so 40 is near what it reaches and 60 is not reached yet; frames then come as fast as they are made. Frame Generation doubles what is shown. Experimental: with 60 fps and DLSS two runs stopped where the world first loads (\"Failed to allocate upload buffer\", issue #9); at 30 fps one PC did too, with its memory for programs (RAM and page file) nearly used up."),
                new Opt("profile", "Profile", false, "1",
                    new string[] { "1", "2", "3", "4" },
                    new string[] { "Profile 1 (the saves so far)", "Profile 2", "Profile 3", "Profile 4" },
                    "Separate players on one PC: each profile has its own saves and game settings (a data folder of its own under %LOCALAPPDATA%\victory), and its own name in the game (Player, Player 2, ...). Profile 1 is the folder every earlier version used."),
                new Opt("priority", "Process priority", true, "normal",
                    new string[] { "normal", "above", "high" },
                    new string[] { "Normal", "Above normal", "High" },
                    "The priority Windows gives the game's process. Changes at once. Higher can steady frame times when other programs are busy."),
                new Opt("build", "Layer build", false, "release",
                    new string[] { "release", "diag" },
                    new string[] { "Release", "Diagnostics (slower; F2 saves the frame)" },
                    "Diagnostics: for finding faults. Needs victory-diag.exe beside the launcher (built from the source with the diagnostics feature; not in the release). While playing, F2 saves the frame being drawn, with everything needed to look at it later, under %LOCALAPPDATA%\\foxhound\\captures (several GB each)."),
                new Opt("log", "Log", false, "full",
                    new string[] { "full", "warn" },
                    new string[] { "Full (for bug reports)", "Warnings only" },
                    "What a run writes to its log file (about 50 MB an hour when full; the last 8 logs are kept)."),
            };
        }

        // The switch set tested on an RTX 4070 SUPER (see scripts\play-foxhound.ps1 for what each is).
        static readonly string[] Base = {
            "VICTORY_THIN=1", "VICTORY_JOIN_PARTS=8", "VICTORY_RELAY=2", "VICTORY_RELAY_COPY=1", "VICTORY_WIDE_BACK=1",
            "VICTORY_CARD_REHASH_RUNS=1", "VICTORY_JOIN_COPIES=1", "VICTORY_CARD_STEPS=2", "VICTORY_CARD_AWAKE=1",
            "VICTORY_CARD_BUFFERS_MIN_KB=64", "VICTORY_INDIRECT_WINDOW=1", "VICTORY_INDIRECT_BATCH=2", "VICTORY_UPLOAD_AHEAD=1",
            "VICTORY_SHOW_AFTER=1", "VICTORY_MAP_THREADS=1", "VICTORY_WC_NO_BACK=1", "VICTORY_WC_NO_BACK_MIN_KB=1024",
            "VICTORY_SOFT_VIEWS=copies", "VICTORY_TEXTURE_POOL=1", "VICTORY_RIPE_BLOCKS=0", "VICTORY_TEXTURE_NO_WAIT=1",
            "VICTORY_TEXTURE_CATCHUP=0", "VICTORY_TEXTURE_STAGE_MS=16", "VICTORY_LEVELS_ON_DEMAND=0", "VICTORY_PRELUDE_UPLOADS=1",
            "VICTORY_SHOW_NEW_LATER=1", "VICTORY_POOL_SMALL=0", "VICTORY_TABLED_REREAD=1", "VICTORY_QUEUE_HOST_TEXTURES=0",
            // A frame's texture passes within 8 ms together; helpers woken at each submission's start (PR #13).
            "VICTORY_TEXSPK_PASS_MS=8", "VICTORY_PASSES_HOT=1",
            // Submissions prepared while the one before is sent, the write watch asked beside the first steps,
            // card steps' slots on the sender (v0.8.2; measured with DLSS Balanced and 60 fps on an RTX 4070 SUPER).
            "VICTORY_SUBMIT_SPLIT=1", "VICTORY_ASK_FIRST=1", "VICTORY_OFF_LINE=1",
            // Write faults open guarded blocks without the guards' lock (issue #8): the title's threads
            // waited 13-17 ms a frame for it; frame time 2-3 % lower (runs mem5/mem6).
            "VICTORY_FAULT_UNLOCKED=1",
            // Stores of the title's into guarded memory done beside the guard, and blocks written again and again
            // left open for 50 ms (session opt1, 2026-11-28, 34 A/B phases: waits for the guards 8.7 -> 2.5 ms a
            // frame, changes of protection 14.3 -> 8.7 ms; on in every short launch after it, no fault seen).
            "VICTORY_STORE_BESIDE=1", "VICTORY_GUARD_HOT=50",
            "VICTORY_HEAP_SYNC_FIRST=1", "VICTORY_SYNC_IN_PLACE=1", "VICTORY_SPANS_QUICK=1", "VICTORY_SYNC_FINE=1",
            "VICTORY_HEAP_SYNC_AT_SUBMIT=1", "VICTORY_HELPER_PRIORITY=1", "VICTORY_AMBIENT=0.8", "VICTORY_AMBIENT_AIR=1.5",
            "VICTORY_AMBIENT_SPECULAR=1", "VICTORY_EARLY_DEPTH=1", "VICTORY_LEAVE_OUT=02384a60fda6f2d0,731a39171b568298",
            "VICTORY_PIPELINE_BOOK=1",
        };

        // Switches that do not change a shader's translation: left out of the stamp that decides
        // whether the shaders are gone through again.
        public static readonly string[] NotOfShaders = {
            "VICTORY_DLSS", "VICTORY_DLSS_MODE", "VICTORY_DLSS_PRESET", "VICTORY_FRAMEGEN", "VICTORY_STREAMLINE_DIR", "VICTORY_VRAM_BUDGET_MB", "VICTORY_ADAPTIVE_STREAMING",
            "VICTORY_PIPELINE_WORKERS", "VICTORY_DSTORAGE_WORKERS", "VICTORY_DSTORAGE_PRIORITY", "VICTORY_D3D12_BACKGROUND",
            "VICTORY_FRAME_INTERVAL_MS", "VICTORY_RECORD", "VICTORY_LOG", "VICTORY_GAME_DIR", "VICTORY_LEVELS_ON_DEMAND", "VICTORY_RIPE_BLOCKS",
            "VICTORY_AMBIENT", "VICTORY_AMBIENT_AIR", "VICTORY_AMBIENT_SPECULAR", "VICTORY_BVH_BUILDER", "VICTORY_DISPLAY", "VICTORY_LAUNCHER_KEYS", "VICTORY_CONTROLS_FILE",
            "VICTORY_PLACED_ORDER", "VICTORY_FRAMEGEN_FRAMES", "VICTORY_DATA_DIR", "VICTORY_GAMERTAG", "VICTORY_TEARING", "VICTORY_FSR_FRAMEGEN", "VICTORY_LEAVE_OUT", "VICTORY_HELPER_PRIORITY", "VICTORY_FG_RECT", "VICTORY_FG_BARS_CLEAR", "VICTORY_BCPACK_SAMPLES",
        };

        public static bool SeriesS(Store s) { return s.Get("resolution", "1440") == "1080"; }

        public static readonly string CaptureDir = Path.Combine(Store.Dir, "captures");

        public static bool DiagThere() { return File.Exists(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "victory-diag.exe")); }

        public static bool Diag(Store s) { return s.Get("build", "release") == "diag" && DiagThere(); }

        public static string StreamlineDir(Store s)
        {
            string dir = s.Get("streamline_dir", "");
            return dir.Length > 0 && File.Exists(Path.Combine(dir, "sl.interposer.dll")) ? dir : "";
        }

        // Where the layer keeps its caches unless told otherwise (victory-core's default).
        public static readonly string DefaultCacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "cache");

        // The cache folder chosen in the launcher, if it is still there ("": the default).
        public static string CacheDir(Store s)
        {
            string dir = s.Get("cache_dir", "");
            return dir.Length > 0 && Directory.Exists(dir) ? dir : "";
        }

        public static bool DlssUsable(Store s, Card card)
        {
            return StreamlineDir(s).Length > 0 && (card.Nvidia || card.Gb == 0);
        }

        public static Dictionary<string, string> Environment_(Store s, Card card)
        {
            Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string kv in Base) { int eq = kv.IndexOf('='); env[kv.Substring(0, eq)] = kv.Substring(eq + 1); }
            string res = s.Get("resolution", "1440");
            if (res == "1440") env["VICTORY_NATIVE_1440P"] = "1";
            string dlss = s.Get("dlss", "balanced");
            if (dlss != "off" && DlssUsable(s, card))
            {
                env["VICTORY_DLSS"] = "1";
                env["VICTORY_DLSS_MODE"] = dlss;
                env["VICTORY_STREAMLINE_DIR"] = StreamlineDir(s);
                string fg = s.Get("framegen", "0");
                if (fg == "1" || fg == "3" || fg == "4")
                {
                    env["VICTORY_FRAMEGEN"] = "1";
                    // 3x and 4x: Multi Frame Generation, RTX 50 only (the layer asks no more than the card can).
                    if (fg != "1" && card.Rtx50) env["VICTORY_FRAMEGEN_FRAMES"] = fg;
                }
            }
            double limit;
            if (double.TryParse(s.Get("vram", "auto"), out limit)) env["VICTORY_VRAM_BUDGET_MB"] = ((int)(limit * 1024)).ToString();
            // Explicit opt-in; all switches below already have engine implementations.
            // Keep the normal graphics settings and shader translation unchanged.
            bool dxAdaptive = s.Get("dx_profile", "standard") == "adaptive";
            if (s.Get("adaptive_streaming", "0") == "1" || dxAdaptive) env["VICTORY_ADAPTIVE_STREAMING"] = "1";
            if (dxAdaptive)
            {
                int threads = System.Environment.ProcessorCount;
                int workers = Math.Max(2, Math.Min(MemoryCheck.RamGb() <= 32.5 ? 6 : 12, threads / 2));
                env["VICTORY_PIPELINE_WORKERS"] = workers.ToString(CultureInfo.InvariantCulture);
                env["VICTORY_DSTORAGE_WORKERS"] = Math.Max(1, Math.Min(8, threads / 2)).ToString(CultureInfo.InvariantCulture);
                env["VICTORY_DSTORAGE_PRIORITY"] = "-1";
            }
            if (s.Get("dx_background", "default") == "paused") env["VICTORY_D3D12_BACKGROUND"] = "0";
            string textures = s.Get("textures", "auto");
            // (auto was "on demand under 11 GB" until 2026-11-28: on a 6 GB card it left a first scene's textures and
            // models missing, ~19,600 waiting; off, as the layer's default, they load)
            if (textures == "ondemand") env["VICTORY_LEVELS_ON_DEMAND"] = "1";
            env["VICTORY_AMBIENT"] = s.Get("ambient", "0.8");
            env["VICTORY_DISPLAY"] = s.Get("display", "fullscreen");
            // Water without its tiled light (the two programs that leave black tiles on NVIDIA).
            if (s.Get("water", "light") == "nopatches") env["VICTORY_LEAVE_OUT"] = env["VICTORY_LEAVE_OUT"] + ",5dc3b25986622949,6f225b641c5b0708";
            // Lossless Scaling (an app the player starts): DLSS Frame Generation off (the DLSS block above sets it only
            // for 1, 3 and 4), borderless full screen, and frames shown at the next refresh, so its capture of the
            // window gets whole frames.
            // AMD FSR 3 frame generation (the layer checks AMD's signatures; without the files it stays off and says so).
            if (s.Get("framegen", "0") == "fsr")
            {
                env["VICTORY_FSR_FRAMEGEN"] = "1";
                // Generation kept inside the picture, the letterbox and binocular bars cleared (VIctory-NVIDIA 12e9a1c9).
                env["VICTORY_FG_RECT"] = "auto";
                env["VICTORY_FG_BARS_CLEAR"] = "1";
            }
            if (s.Get("framegen", "0") == "lossless")
            {
                // As in the one Lossless Scaling session that did not freeze the development PC (2026-11-30): a window
                // (the app scales it), our helper threads at normal priority, frames at the next refresh, and 2.5 GB of
                // the card left to the app when the card's memory is set to automatic.
                env["VICTORY_DISPLAY"] = "windowed";
                env["VICTORY_TEARING"] = "0";
                env["VICTORY_HELPER_PRIORITY"] = "0";
                if (!env.ContainsKey("VICTORY_VRAM_BUDGET_MB") && card.Gb > 4) env["VICTORY_VRAM_BUDGET_MB"] = ((int)((card.Gb - 2.5) * 1024)).ToString();
            }
            env["VICTORY_LAUNCHER_KEYS"] = "1";
            if (!File.Exists(ControlSet.FilePath)) new ControlSet().Save();
            env["VICTORY_CONTROLS_FILE"] = ControlSet.FilePath;
            if (CacheDir(s).Length > 0) env["VICTORY_CACHE_DIR"] = CacheDir(s);
            string fps = s.Get("fps", "title");
            if (fps == "40") env["VICTORY_FRAME_INTERVAL_MS"] = "25";
            else if (fps == "60") env["VICTORY_FRAME_INTERVAL_MS"] = "16.667";
            // Profiles 2-4: saves and settings in a data folder of their own (issue #11).
            string profile = s.Get("profile", "1");
            if (profile == "2" || profile == "3" || profile == "4")
            {
                env["VICTORY_DATA_DIR"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data-profile" + profile);
                env["VICTORY_GAMERTAG"] = "Player " + profile;
            }
            env["VICTORY_LOG"] = s.Get("log", "full") == "warn" ? "warn" : "info";
            if (Diag(s)) env["VICTORY_RECORD"] = CaptureDir;
            foreach (string raw in s.Get("extra", "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.StartsWith("#")) continue;
                string name = line.Substring(0, eq).Trim();
                if (!name.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) name = "VICTORY_" + name;
                env[name.ToUpperInvariant()] = line.Substring(eq + 1).Trim();
            }
            return env;
        }

        // The title's executable in a folder (or one folder below it); null: none or several.
        public static string FindExecutable(string folder)
        {
            try
            {
                string found = OneExecutable(folder);
                if (found != null) return found;
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    found = OneExecutable(sub);
                    if (found != null) return found;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static string OneExecutable(string folder)
        {
            string[] exes;
            try { exes = Directory.GetFiles(folder, "*.exe"); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (exes.Length == 1) return exes[0];
            string game = null;
            int games = 0;
            foreach (string e in exes)
                if (Path.GetFileName(e).StartsWith("game", StringComparison.OrdinalIgnoreCase)) { game = e; games++; }
            return games == 1 ? game : null;
        }
    }

    // The "Recommended settings" button: looks at the graphics card (model, memory), the monitor (pixels, refresh
    // rate), the RAM, the processor's threads and Windows' GPU scheduling, and picks the lists' values for the
    // highest frame rate that keeps the picture. Measured on one PC only (RTX 4070 SUPER 12 GB, 1440p, 32 GB,
    // 16 threads): what is chosen for other hardware follows the rules below, not tests, and the window says so.
    static class Recommended
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
            public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode dm);

        // The primary monitor's mode in real pixels (whatever Windows' scaling is) and its refresh rate; zeros: not known.
        public static void Monitor(out int width, out int height, out int hz)
        {
            width = height = hz = 0;
            try
            {
                DevMode dm = new DevMode();
                dm.Size = (short)Marshal.SizeOf(typeof(DevMode));
                if (EnumDisplaySettingsW(null, -1, ref dm)) { width = dm.PelsWidth; height = dm.PelsHeight; hz = dm.DisplayFrequency; }
            }
            catch (Exception) { }
        }

        // 20, 30, 40, 50 for a GeForce RTX card of that series; 0: another card.
        static int RtxSeries(Card card)
        {
            if (!card.Nvidia) return 0;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(card.Name, @"RTX\s*(\d\d)\d\d");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        // Windows' hardware-accelerated GPU scheduling, which DLSS Frame Generation needs: 1 on, 0 off, -1 not known.
        static int GpuScheduling()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
                {
                    object v = k == null ? null : k.GetValue("HwSchMode");
                    if (v == null) return -1;
                    return Convert.ToInt32(v) == 2 ? 1 : 0;
                }
            }
            catch (Exception) { return -1; }
        }

        // What was found, the values to set (list key, value) in the lists' order, and what the user should know.
        public static List<KeyValuePair<string, string>> For(Store store, Card card, out string found, List<string> notes)
        {
            int width, height, hz;
            Monitor(out width, out height, out hz);
            double ram = MemoryCheck.RamGb();
            int threads = Environment.ProcessorCount;
            found = string.Format("Graphics card: {0}\nMonitor: {1}\nRAM: {2}\nProcessor: {3} threads",
                card.Gb > 0 ? string.Format("{0}, {1:0.#} GB", card.Name, card.Gb) : "not found",
                width > 0 ? string.Format("{0} x {1}{2}", width, height, hz > 1 ? ", " + hz + " Hz" : "") : "not found",
                // (Windows reports a little less than is installed: 31.2 of 32 GB.)
                ram > 0 ? string.Format("{0:0} GB", Math.Ceiling(ram)) : "not found",
                threads);
            List<KeyValuePair<string, string>> picks = new List<KeyValuePair<string, string>>();
            // The console profile and the output: by the card's memory, then by the monitor (v0.8.2 tiers; measured on a
            // 12 GB card only, the others follow from memory use: the Series X profile takes about 11.6 GB at 1440p).
            string res = store.Get("resolution", "1440");
            if (card.Gb <= 0) notes.Add("No graphics card was found: the resolution is left as it is.");
            else if (card.Gb < 10)
            {
                res = "1080";
                notes.Add(string.Format("{0:0} GB of card memory: the Series S profile (1080p inside), the lightest on memory. Close other programs that use the graphics card.", card.Gb));
            }
            else if (card.Gb >= 15.5 && height >= 2160)
            {
                res = "4k";
                notes.Add("4K monitor and 16 GB or more of card memory: 4K output. Not tested on the development PC, which has a 1440p monitor.");
            }
            else
            {
                res = "1440";
                if (height > 0 && height < 1440) notes.Add(string.Format("The monitor is {0} x {1}: the 1440p picture is scaled to it.", width, height));
                else if (height >= 2160) notes.Add("4K monitor, but under 16 GB of card memory: 1440p, scaled to the monitor.");
            }
            picks.Add(new KeyValuePair<string, string>("resolution", res));
            // DLSS: the scene's size. The processor is the limit on the tested PC, so the sharper modes cost little.
            bool usable = Settings.DlssUsable(store, card);
            int series = RtxSeries(card);
            bool generate = false;
            if (usable)
            {
                // Under 10 GB: Performance (memory); 10 to 19 GB: Balanced (4K: Performance); 20 GB and more: Quality (4K: Balanced).
                string mode = card.Gb > 0 && card.Gb < 10 ? "performance"
                    : card.Gb >= 19.5 ? (res == "4k" ? "balanced" : "quality")
                    : res == "4k" ? "performance" : "balanced";
                picks.Add(new KeyValuePair<string, string>("dlss", mode));
                // Frame Generation: left off. On the tested PC (2026-11-29) it held the title at 14 fps (the present
                // call blocked about 67 ms a frame), cost 1.4 GB of card memory and smeared the interface when
                // the picture without it was missing.
                if (series >= 40)
                    notes.Add("Frame Generation is left off: on the tested PC it dropped the game to 14 fps and smeared the interface. It can still be turned on by hand.");
                picks.Add(new KeyValuePair<string, string>("framegen", generate ? "1" : "0"));
            }
            else if (card.Nvidia && series >= 20 && Settings.StreamlineDir(store).Length == 0)
                notes.Add("DLSS is not set up: choose the Streamline folder above, then press this button again.");
            // 60: the title's limit lifted. On the tested PC (2026-11-30, 300 s from the bench save) gameplay went from
            // 30.0 to 38.8 fps median (never under 33.5 there), busy scenes from 30.0 to 31.7, the picture the same.
            // The two stops with 60 (issue #9) were PCs short of memory for programs: 60 only with 30 GB of RAM or
            // more and 12 processor threads or more.
            // v0.8.2 (user's choice, 2026-11-30): a steady 30 is recommended for everyone; 60 raises light scenes
            // only and makes the rate swing between them and busy ones.
            picks.Add(new KeyValuePair<string, string>("fps", "title"));
            if (ram >= 30 && threads >= 12) notes.Add("Frame rate 30, steady. 60 can be chosen by hand: more frames in light scenes (about 39 fps tested), busy city scenes stay near 20-30, so the rate swings.");
            else notes.Add("Frame rate 30, steady (60 also needs 30 GB of RAM and 12 processor threads or more).");
            picks.Add(new KeyValuePair<string, string>("vram", "auto"));
            picks.Add(new KeyValuePair<string, string>("textures", "auto"));
            picks.Add(new KeyValuePair<string, string>("ambient", "0.8"));
            // v0.8.2 fixed the water's dark blocks: its lighting is on again for everyone.
            picks.Add(new KeyValuePair<string, string>("water", "light"));
            if (card.Amd) notes.Add("AMD card: no DLSS; the game's own FidelityFX upscaling is used. AMD FSR 3 frame generation can be turned on by hand (smoother, some artefacts in rain and on edges).");
            if (generate) notes.Add("Frame rate 30 with Frame Generation: 60 frames a second are shown.");
            if (ram > 0 && ram < 30) notes.Add(string.Format("{0:0} GB of RAM: the tested PC has 32 GB, and the game uses about 48 GB of memory in all. The page file must cover the rest (Play warns when it cannot).", ram));
            if (threads < 12) notes.Add(string.Format("{0} processor threads (tested: 16): the processor is the limit in busy scenes, expect under 30 fps there.", threads));
            return picks;
        }

        // Shows what was found and what would change, and sets it if the user agrees. Whether anything was set.
        // `quiet`: nothing is shown when the settings are the recommended ones already (the first start's look).
        public static bool Ask(IWin32Window owner, Store store, Card card, bool quiet)
        {
            string found;
            List<string> notes = new List<string>();
            List<KeyValuePair<string, string>> picks = For(store, card, out found, notes);
            Opt[] options = Settings.Options(card);
            StringBuilder text = new StringBuilder();
            text.Append("Found on this PC\n").Append(found).Append("\n\nRecommended\n");
            int changes = 0;
            foreach (KeyValuePair<string, string> pick in picks)
            {
                Opt o = Array.Find(options, delegate(Opt x) { return x.Key == pick.Key; });
                if (o == null) continue;
                int to = Array.IndexOf(o.Values, pick.Value), from = Array.IndexOf(o.Values, store.Get(o.Key, o.Otherwise));
                if (to < 0) continue;
                text.Append(o.Label).Append(": ").Append(o.Names[to]);
                if (from != to) { changes++; text.Append("   (now: ").Append(from < 0 ? "?" : o.Names[from]).Append(")"); }
                text.Append("\n");
            }
            if (notes.Count > 0)
            {
                text.Append("\nNotes\n");
                foreach (string note in notes) text.Append("- ").Append(note).Append("\n");
            }
            text.Append("\nMeasured on one PC (RTX 4070 SUPER 12 GB, 1440p). For other hardware these are rules, not test results.");
            if (changes == 0)
            {
                if (quiet) return false;
                MessageBox.Show(owner, text + "\n\nThe settings are these already.", "Recommended settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (MessageBox.Show(owner, text + string.Format("\n\nSet {0}?", changes == 1 ? "this 1 setting" : "these " + changes + " settings"),
                    "Recommended settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;
            foreach (KeyValuePair<string, string> pick in picks) store.Set(pick.Key, pick.Value);
            store.Save();
            return true;
        }
    }

    // Display scaling (issue #38). The forms are laid out by hand in pixels of a 96-DPI screen, while their
    // fonts, given in points, grow with the display's scaling; at 150 % the text no longer fitted its places.
    // Each form's finished layout is scaled once by the display's DPI before it is shown (WinForms' own
    // automatic scaling is off, so nothing is scaled twice). FOXHOUND_TEST_DPI=<dpi> lays the windows out as
    // at that DPI on any screen (fonts made bigger to match), to check them without changing Windows.
    static class Scaling
    {
        static readonly float screen = ScreenDpi();
        public static readonly float Dpi = TestDpi() > 0 ? TestDpi() : screen;

        static float ScreenDpi()
        {
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX > 0 ? g.DpiX : 96f; }
            catch (Exception) { return 96f; }
        }

        static float TestDpi()
        {
            float v;
            string t = Environment.GetEnvironmentVariable("FOXHOUND_TEST_DPI");
            return t != null && float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 72f && v <= 480f ? v : 0f;
        }

        // A font of `points` as it looks at Dpi (the screen's own unless testing).
        public static Font Font(string name, float points)
        {
            return new Font(name, points * Dpi / screen);
        }

        public static void Fit(Form f)
        {
            float k = Dpi / 96f;
            Point at = f.Location;
            Size before = f.ClientSize;
            if (Math.Abs(k - 1f) >= 0.01f) f.Scale(new SizeF(k, k));
            f.Location = at;
            // Windows keeps a window within the screen: what does not fit is reached by scrolling.
            Size full = new Size((int)Math.Round(before.Width * k), (int)Math.Round(before.Height * k));
            Rectangle work = Screen.FromPoint(at).WorkingArea;
            int chromeW = f.Width - f.ClientSize.Width, chromeH = f.Height - f.ClientSize.Height;
            if (full.Width + chromeW > work.Width || full.Height + chromeH > work.Height)
            {
                f.Size = new Size(Math.Min(full.Width + chromeW, work.Width), Math.Min(full.Height + chromeH, work.Height));
                f.AutoScroll = true;
                f.AutoScrollMinSize = full;
            }
        }
    }

    class ScaledForm : Form
    {
        bool fitted;

        protected override void OnLoad(EventArgs e)
        {
            if (!fitted) { fitted = true; Scaling.Fit(this); }
            base.OnLoad(e);
        }
    }

    // Native accessible button with custom rendering, mouse/keyboard focus and rounded surface.
    sealed class StudioButton : Button
    {
        readonly bool primary;
        bool hover;
        public StudioButton(bool accent) {
            primary=accent;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer, true);
            Cursor=Cursors.Hand;
            MouseEnter+=delegate { hover=true; Invalidate(); };
            MouseLeave+=delegate { hover=false; Invalidate(); };
            GotFocus+=delegate { Invalidate(); }; LostFocus+=delegate { Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent==null?Theme.Back:Parent.BackColor);
            Rectangle bounds=new Rectangle(1,1,Math.Max(1,Width-3),Math.Max(1,Height-3));
            using(var shape=Round(bounds,9)) {
                if(primary && Enabled) {
                    using(var brush=new System.Drawing.Drawing2D.LinearGradientBrush(bounds,hover?Color.FromArgb(255,176,200):Color.FromArgb(255,140,188),Color.FromArgb(249,183,123),10f)) e.Graphics.FillPath(brush,shape);
                } else {
                    using(var brush=new SolidBrush(hover&&Enabled?Color.FromArgb(55,43,66):Theme.Panel)) e.Graphics.FillPath(brush,shape);
                    using(var pen=new Pen(Focused?Theme.Accent:Color.FromArgb(58,53,75))) e.Graphics.DrawPath(pen,shape);
                }
            }
            TextRenderer.DrawText(e.Graphics,Text,Font,bounds,!Enabled?Theme.Dim:primary?Color.FromArgb(30,18,34):ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(bounds,-4,-4));
        }
        static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r,int rad) {
            var p=new System.Drawing.Drawing2D.GraphicsPath(); int d=Math.Max(1,Math.Min(rad*2,Math.Min(r.Width,r.Height)));
            p.AddArc(r.Left,r.Top,d,d,180,90); p.AddArc(r.Right-d,r.Top,d,d,270,90); p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.Left,r.Bottom-d,d,d,90,90); p.CloseFigure(); return p;
        }
    }

    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(15, 15, 24);
        public static readonly Color Panel = Color.FromArgb(31, 29, 43);
        public static readonly Color Text = Color.FromArgb(232, 234, 238);
        public static readonly Color Dim = Color.FromArgb(160, 166, 178);
        public static readonly Color Accent = Color.FromArgb(251, 135, 184);
        public static readonly Color Good = Color.FromArgb(120, 200, 130);
        public static readonly Font Body = Scaling.Font("Segoe UI", 9.5f);
        public static readonly Font Small = Scaling.Font("Segoe UI", 8.5f);
        public static readonly Font Head = Scaling.Font("Segoe UI Semibold", 20f);

        public static Button Button(string text, bool accent)
        {
            Button b = new StudioButton(accent);
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = accent ? Accent : Color.FromArgb(70, 75, 88);
            b.BackColor = accent ? Accent : Panel;
            b.ForeColor = accent ? Color.Black : Text;
            b.Font = accent ? Scaling.Font("Segoe UI Semibold", 10.5f) : Body;
            b.Height = 34;
            return b;
        }

        public static Label Label(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text; l.Font = font; l.ForeColor = color; l.BackColor = Color.Transparent; l.AutoSize = true;
            return l;
        }
    }

    // The rows of options: a label, a list, and (in the F1 menu) when a change takes effect.
    class OptionsPanel : Panel
    {
        readonly Store store;
        readonly Card card;
        readonly Opt[] options;
        readonly Dictionary<string, ComboBox> boxes = new Dictionary<string, ComboBox>();
        readonly Dictionary<string, string> atStart = new Dictionary<string, string>();
        bool filling;
        public Label Hint;
        public event Action<Opt> Changed;

        public OptionsPanel(Store store, Card card, bool menu, int width)
        {
            this.store = store; this.card = card;
            options = Settings.Options(card);
            BackColor = Theme.Back;
            Width = width;
            int y = 0, labelWidth = 130, tagWidth = menu ? 96 : 0;
            foreach (Opt o in options)
            {
                Label l = Theme.Label(o.Label, Theme.Body, Theme.Text);
                l.Location = new Point(0, y + 5);
                Controls.Add(l);
                ComboBox c = new ComboBox();
                c.DropDownStyle = ComboBoxStyle.DropDownList;
                c.FlatStyle = FlatStyle.Flat;
                c.BackColor = Theme.Panel; c.ForeColor = Theme.Text; c.Font = Theme.Body;
                c.Location = new Point(labelWidth, y);
                c.Width = width - labelWidth - tagWidth - (menu ? 10 : 0);
                c.Items.AddRange(o.Names);
                c.Tag = o;
                c.SelectedIndexChanged += OnPick;
                c.Enter += delegate(object sender, EventArgs e) { ShowHint((Opt)((ComboBox)sender).Tag); };
                Controls.Add(c);
                boxes[o.Key] = c;
                if (menu)
                {
                    Label tag = Theme.Label(o.Live ? "at once" : "after restart", Theme.Small, o.Live ? Theme.Good : Theme.Accent);
                    tag.Location = new Point(width - tagWidth, y + 6);
                    Controls.Add(tag);
                }
                y += 32;
            }
            Hint = new Label();
            Hint.Font = Theme.Small; Hint.ForeColor = Theme.Dim; Hint.BackColor = Theme.Back;
            Hint.Location = new Point(0, y + 4);
            Hint.Size = new Size(width, 64);
            Controls.Add(Hint);
            Height = y + 72;
            Fill();
            foreach (Opt o in options) atStart[o.Key] = store.Get(o.Key, o.Otherwise);
        }

        // Selections from the store; lists that cannot apply are greyed.
        public void Fill()
        {
            filling = true;
            foreach (Opt o in options)
            {
                ComboBox c = boxes[o.Key];
                int at = Array.IndexOf(o.Values, store.Get(o.Key, o.Otherwise));
                c.SelectedIndex = at < 0 ? Array.IndexOf(o.Values, o.Otherwise) : at;
            }
            bool dlss = Settings.DlssUsable(store, card);
            boxes["dlss"].Enabled = dlss;
            // (Lossless Scaling needs no DLSS: the choice stays open on every card.)
            boxes["framegen"].Enabled = true;
            boxes["build"].Enabled = Settings.DiagThere();
            filling = false;
        }

        // The options changed since this panel was made that need a restart.
        public int WaitingForRestart()
        {
            int n = 0;
            foreach (Opt o in options)
                if (!o.Live && atStart[o.Key] != store.Get(o.Key, o.Otherwise)) n++;
            return n;
        }

        void ShowHint(Opt o)
        {
            string more = "";
            if (o.Key == "dlss" && !Settings.DlssUsable(store, card) || o.Key == "framegen" && !Settings.DlssUsable(store, card) && store.Get("framegen", "0") != "lossless")
                more = Settings.SeriesS(store) ? " (Not with the Series S profile.)"
                    : !card.Nvidia && card.Gb > 0 ? " (No NVIDIA card found.)" : " (Set the Streamline folder in the launcher window first.)";
            Hint.Text = o.Hint + more;
        }

        void OnPick(object sender, EventArgs e)
        {
            if (filling) return;
            ComboBox c = (ComboBox)sender;
            Opt o = (Opt)c.Tag;
            if (c.SelectedIndex < 0) return;
            store.Set(o.Key, o.Values[c.SelectedIndex]);
            // Frame generation of AMD's or Lossless Scaling's with DLSS Quality froze the development PC; with Balanced not.
            string fgNow = store.Get("framegen", "0"), dlssNow = store.Get("dlss", "balanced");
            if (o.Key == "framegen" && (fgNow == "fsr" || fgNow == "lossless") && (dlssNow == "quality" || dlssNow == "dlaa")) store.Set("dlss", "balanced");
            store.Save();
            Fill();
            ShowHint(o);
            if (Changed != null) Changed(o);
        }
    }

    class LoadingForm : ScaledForm
    {
        readonly Label stage, detail;
        readonly ProgressBar bar;
        readonly Button skip;
        public event Action Cancelled, Skipped;

        public LoadingForm()
        {
            Text = "VI Adaptive Engine | Vice City Edition";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ControlBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(560, 236);
            Label head = Theme.Label("Getting ready", Theme.Head, Theme.Text);
            head.Location = new Point(24, 18);
            stage = Theme.Label("", Theme.Body, Theme.Text);
            stage.Location = new Point(26, 66);
            bar = new ProgressBar();
            bar.Location = new Point(26, 94); bar.Size = new Size(508, 14);
            bar.Style = ProgressBarStyle.Marquee; bar.MarqueeAnimationSpeed = 25;
            detail = new Label();
            detail.Font = Theme.Small; detail.ForeColor = Theme.Dim;
            detail.Location = new Point(26, 114); detail.Size = new Size(508, 66);
            Button cancel = Theme.Button("Cancel", false);
            cancel.Location = new Point(444, 186); cancel.Width = 90;
            cancel.Click += delegate { if (Cancelled != null) Cancelled(); };
            skip = Theme.Button("Skip: compile while playing", false);
            skip.Location = new Point(236, 186); skip.Width = 198;
            skip.Visible = false;
            skip.Click += delegate { skip.Enabled = false; if (Skipped != null) Skipped(); };
            Controls.AddRange(new Control[] { head, stage, bar, detail, skip, cancel });
        }

        // done < 0 or total <= 0: no known end (the bar runs to and fro).
        // The pipelines can be left to the run (it compiles what is missing while playing).
        public void CanSkip(bool can) { skip.Visible = can; skip.Enabled = can; }

        public void Show_(string stageText, string detailText, int done, int total)
        {
            stage.Text = stageText;
            detail.Text = detailText;
            if (total > 0 && done >= 0)
            {
                bar.Style = ProgressBarStyle.Continuous;
                bar.Maximum = total; bar.Value = Math.Min(done, total);
            }
            else bar.Style = ProgressBarStyle.Marquee;
        }
    }

    // The settings while playing (F1).
    // The keyboard and mouse controls: %LOCALAPPDATA%\foxhound\controls.txt. The game reads it
    // (VICTORY_CONTROLS_FILE) when it starts and again within half a second of every change.
    // Lines "<function> <key> <key>" (virtual keys in hex, 0 for none), "mouse 0|1",
    // "sensitivity <x>", "invert_y 0|1", "deadzone <x>". A gamepad works beside them.
    class ControlSet
    {
        public static readonly string FilePath = Path.Combine(Store.Dir, "controls.txt");
        public static readonly string[] Names = {
            "menu", "view", "a", "b", "x", "y", "up", "down", "left", "right", "lb", "rb",
            "ls", "rs", "lt", "rt", "move_up", "move_down", "move_left", "move_right",
            "look_up", "look_down", "look_left", "look_right",
        };
        public static readonly string[] Labels = {
            "Menu (Start)", "View (Back)", "A", "B", "X", "Y", "D-pad up", "D-pad down", "D-pad left", "D-pad right",
            "Left bumper (LB)", "Right bumper (RB)", "Left stick click (LS)", "Right stick click (RS)",
            "Left trigger (LT)", "Right trigger (RT)", "Move forward", "Move back", "Move left", "Move right",
            "Look up", "Look down", "Look left", "Look right",
        };
        // The same as the game's own defaults (gameinput.rs, FUNCTIONS).
        static readonly int[] Defaults = {
            0x1B, 0, 0x09, 0, 0x0D, 0x20, 0x08, 0, 0x58, 0, 0x59, 0, 0x26, 0, 0x28, 0, 0x25, 0, 0x27, 0,
            0x51, 0, 0x45, 0, 0x46, 0x10, 0x48, 0x04, 0x5A, 0x02, 0x43, 0x01,
            0x57, 0, 0x53, 0, 0x41, 0, 0x44, 0, 0x49, 0, 0x4B, 0, 0x4A, 0, 0x4C, 0,
        };
        public readonly int[] Keys = new int[48];
        public bool Mouse = true;
        public double Sensitivity = 1.0;
        public bool InvertY;
        public double Deadzone = 0.2;

        public ControlSet() { Reset(); }

        public void Reset()
        {
            Array.Copy(Defaults, Keys, Keys.Length);
            Mouse = true; Sensitivity = 1.0; InvertY = false; Deadzone = 0.2;
        }

        public static ControlSet Load()
        {
            ControlSet c = new ControlSet();
            if (!File.Exists(FilePath)) return c;
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] w = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (w.Length < 2) continue;
                    double v;
                    if (w[0] == "mouse") c.Mouse = w[1] != "0";
                    else if (w[0] == "invert_y") c.InvertY = w[1] == "1";
                    else if (w[0] == "sensitivity" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.Sensitivity = v;
                    else if (w[0] == "deadzone" && double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) c.Deadzone = v;
                    else
                    {
                        int i = Array.IndexOf(Names, w[0]);
                        if (i < 0) continue;
                        for (int k = 0; k < 2; k++)
                        {
                            int key = 0;
                            if (k + 1 < w.Length) int.TryParse(w[k + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out key);
                            c.Keys[2 * i + k] = key & 0xFF;
                        }
                    }
                }
            }
            catch (IOException) { }
            return c;
        }

        public void Save()
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < Names.Length; i++)
                b.AppendFormat(CultureInfo.InvariantCulture, "{0} {1:X2} {2:X2}\n", Names[i], Keys[2 * i], Keys[2 * i + 1]);
            b.AppendFormat(CultureInfo.InvariantCulture, "mouse {0}\nsensitivity {1:0.##}\ninvert_y {2}\ndeadzone {3:0.##}\n",
                Mouse ? 1 : 0, Sensitivity, InvertY ? 1 : 0, Deadzone);
            try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(FilePath, b.ToString()); }
            catch (IOException) { }
        }

        public static string KeyName(int vk)
        {
            switch (vk)
            {
                case 0: return "-";
                case 0x01: return "Mouse left";
                case 0x02: return "Mouse right";
                case 0x04: return "Mouse middle";
                case 0x05: return "Mouse side 1";
                case 0x06: return "Mouse side 2";
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x10: return "Shift";
                case 0x11: return "Ctrl";
                case 0x12: return "Alt";
                case 0x14: return "Caps Lock";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
            }
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            return ((Keys)vk).ToString();
        }
    }

    // Keys and mouse buttons for each pad function, and the mouse's camera settings. Each change
    // is saved at once (a running game takes it within half a second).
    class ControlsForm : ScaledForm
    {
        readonly ControlSet set = ControlSet.Load();
        readonly Button[] cells = new Button[48];
        readonly Label hint;
        readonly CheckBox mouse, invert;
        readonly NumericUpDown sensitivity;
        Button listening;
        bool justBound;
        bool filling;   // (setting the boxes saves nothing)

        public ControlsForm(bool overGame)
        {
            Text = "Foxhound controls";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false; TopMost = overGame; KeyPreview = true;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Body;
            AutoScaleMode = AutoScaleMode.None;
            Label head = Theme.Label("Controls: keyboard and mouse", Theme.Head, Theme.Text);
            head.Location = new Point(24, 16);
            hint = Theme.Label("Click a key, then press a key or a mouse button for it. Delete clears it. A gamepad works beside these.", Theme.Small, Theme.Dim);
            hint.Location = new Point(26, 54);
            Controls.AddRange(new Control[] { head, hint });
            for (int i = 0; i < 24; i++)
            {
                int col = i / 12, row = i % 12;
                int x = 24 + col * 440, y = 84 + row * 32;
                Label l = Theme.Label(ControlSet.Labels[i], Theme.Body, Theme.Text);
                l.Location = new Point(x, y + 6);
                Controls.Add(l);
                for (int k = 0; k < 2; k++)
                {
                    Button b = Theme.Button("", false);
                    b.Height = 28; b.Width = 118;
                    b.Location = new Point(x + 170 + k * 126, y);
                    b.Tag = 2 * i + k;
                    b.Click += delegate(object sender, EventArgs e) { Clicked((Button)sender); };
                    b.MouseDown += delegate(object sender, MouseEventArgs e) { Pressed((Button)sender, e); };
                    cells[2 * i + k] = b;
                    Controls.Add(b);
                }
            }
            int my = 84 + 12 * 32 + 14;
            mouse = new CheckBox(); mouse.Text = "The mouse turns the camera (the cursor is hidden over the game)";
            mouse.AutoSize = true; mouse.ForeColor = Theme.Text; mouse.Location = new Point(26, my);
            mouse.CheckedChanged += delegate { if (filling) return; set.Mouse = mouse.Checked; set.Save(); };
            Label sl = Theme.Label("Sensitivity", Theme.Body, Theme.Text);
            sl.Location = new Point(26, my + 34);
            sensitivity = new NumericUpDown();
            sensitivity.DecimalPlaces = 1; sensitivity.Increment = 0.1m; sensitivity.Minimum = 0.1m; sensitivity.Maximum = 5m;
            sensitivity.Width = 70; sensitivity.Location = new Point(110, my + 31);
            sensitivity.ValueChanged += delegate { if (filling) return; set.Sensitivity = (double)sensitivity.Value; set.Save(); };
            invert = new CheckBox(); invert.Text = "Invert vertical"; invert.AutoSize = true; invert.ForeColor = Theme.Text;
            invert.Location = new Point(210, my + 33);
            invert.CheckedChanged += delegate { if (filling) return; set.InvertY = invert.Checked; set.Save(); };
            Button defaults = Theme.Button("Defaults", false);
            defaults.Width = 120; defaults.Location = new Point(24 + 880 - 254, my + 26);
            defaults.Click += delegate { set.Reset(); set.Save(); Fill(); };
            Button done = Theme.Button("Done", true);
            done.Width = 120; done.Location = new Point(24 + 880 - 120, my + 26);
            done.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { mouse, sl, sensitivity, invert, defaults, done });
            ClientSize = new Size(24 + 880 + 24, my + 26 + 34 + 20);
            Fill();
        }

        void Fill()
        {
            filling = true;
            for (int n = 0; n < 48; n++) cells[n].Text = ControlSet.KeyName(set.Keys[n]);
            mouse.Checked = set.Mouse;
            sensitivity.Value = Math.Max(sensitivity.Minimum, Math.Min(sensitivity.Maximum, (decimal)set.Sensitivity));
            invert.Checked = set.InvertY;
            filling = false;
        }

        void Clicked(Button b)
        {
            if (justBound) { justBound = false; return; }
            if (listening != null) listening.Text = ControlSet.KeyName(set.Keys[(int)listening.Tag]);
            listening = b;
            b.Text = "press a key...";
        }

        // While a key is being chosen, a mouse button pressed over it is the choice.
        void Pressed(Button b, MouseEventArgs e)
        {
            if (listening == null) return;
            int vk = e.Button == MouseButtons.Left ? 0x01 : e.Button == MouseButtons.Right ? 0x02 : e.Button == MouseButtons.Middle ? 0x04
                : e.Button == MouseButtons.XButton1 ? 0x05 : e.Button == MouseButtons.XButton2 ? 0x06 : 0;
            if (vk == 0) return;
            justBound = e.Button == MouseButtons.Left;
            Bind(vk);
        }

        void Bind(int vk)
        {
            int n = (int)listening.Tag;
            set.Keys[n] = vk;
            set.Save();
            listening.Text = ControlSet.KeyName(vk);
            listening = null;
            string also = "";
            for (int m = 0; m < 48; m++)
                if (vk != 0 && m != n && set.Keys[m] == vk) also += (also.Length > 0 ? ", " : "") + ControlSet.Labels[m / 2];
            hint.Text = also.Length > 0 ? ControlSet.KeyName(vk) + " is also: " + also + "." : "Saved.";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (listening != null)
            {
                Keys k = keyData & System.Windows.Forms.Keys.KeyCode;
                if (k == System.Windows.Forms.Keys.F1 || k == System.Windows.Forms.Keys.F2)
                {
                    hint.Text = "F1 and F2 belong to the launcher (settings, frame capture).";
                    return true;
                }
                Bind(k == System.Windows.Forms.Keys.Delete ? 0 : (int)k & 0xFF);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    class MenuForm : ScaledForm
    {
        readonly OptionsPanel panel;
        readonly Label waiting, liveLabel;
        readonly ComboBox area;
        readonly LiveSceneMetrics live;
        readonly System.Windows.Forms.Timer liveTimer = new System.Windows.Forms.Timer();
        public event Action Back, Restart, Quit;
        public event Action<Opt> Changed;

        public MenuForm(Store store, Card card, LiveSceneMetrics live)
        {
            this.live = live;
            Text = "VI Adaptive | Live Studio";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Back;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(680, 520);
            Padding = new Padding(1);
            Label head = Theme.Label("VI LIVE STUDIO", Theme.Head, Theme.Text);
            head.Location = new Point(28, 20);
            Label note = Theme.Label("F1 or Esc: back to the game. The game keeps running behind this menu.", Theme.Small, Theme.Dim);
            note.Location = new Point(30, 58);
            panel = new OptionsPanel(store, card, true, 624);
            panel.Location = new Point(28, 278);
            panel.Changed += delegate(Opt o) { Count(); if (Changed != null) Changed(o); };
            waiting = Theme.Label("", Theme.Small, Theme.Accent);
            waiting.Location = new Point(30, 278 + panel.Height + 2);
            Label other = Theme.Label("Game folder, Streamline folder and further switches: in the launcher window, after quitting.", Theme.Small, Theme.Dim);
            other.Location = new Point(30, 278 + panel.Height + 22);
            int by = 278 + panel.Height + 52;
            Button back = Theme.Button("Back to the game", true);
            back.Location = new Point(28, by); back.Width = 160;
            Button keys = Theme.Button("Controls", false);
            keys.Location = new Point(198, by); keys.Width = 130;
            keys.Click += delegate { using (ControlsForm f = new ControlsForm(true)) f.ShowDialog(this); };
            back.Click += delegate { if (Back != null) Back(); };
            Button restart = Theme.Button("Restart the game", false);
            restart.Location = new Point(338, by); restart.Width = 150;
            restart.Click += delegate
            {
                if (Ask("Restart the game now?\n\nSettings marked \"after restart\" take effect. Progress since the title's last save is lost.") && Restart != null) Restart();
            };
            Button quit = Theme.Button("Quit the game", false);
            quit.Location = new Point(498, by); quit.Width = 154;
            quit.Click += delegate
            {
                if (Ask("Quit the game?\n\nProgress since the title's last save is lost.") && Quit != null) Quit();
            };
            liveLabel = new Label();
            liveLabel.Location=new Point(28,88); liveLabel.Size=new Size(624,126);
            liveLabel.Font=Theme.Body; liveLabel.ForeColor=Theme.Text; liveLabel.BackColor=Theme.Panel;
            liveLabel.Text="En attente des mesures du moteur...";
            area=new ComboBox(); area.DropDownStyle=ComboBoxStyle.DropDownList; area.Font=Theme.Body;
            area.Location=new Point(28,226); area.Size=new Size(188,30);
            area.Items.AddRange(LiveSceneMetrics.Areas);
            area.SelectedIndex=0;
            if(live!=null) area.SelectedItem=live.Area;
            area.SelectedIndexChanged+=delegate { if(live!=null && area.SelectedItem!=null) live.SelectArea(area.SelectedItem.ToString()); };
            Button mark=Theme.Button("Signaler un defaut",false);
            mark.Location=new Point(228,222); mark.Width=174;
            mark.Click+=delegate { if(live!=null) live.MarkIssue(); };
            Button learn=Theme.Button("Bilan de zone",false);
            learn.Location=new Point(414,222); learn.Width=238;
            learn.Click+=delegate { if(live!=null) MessageBox.Show(this,live.AreaSummary(),"Zone / mesures cumulees",MessageBoxButtons.OK,MessageBoxIcon.Information); };
            liveTimer.Interval=1000;
            liveTimer.Tick+=delegate { liveLabel.Text=live==null?"Telemetrie non disponible":live.Display(); };
            VisibleChanged+=delegate { if(Visible){ liveLabel.Text=live==null?"Telemetrie non disponible":live.Display(); liveTimer.Start(); } else liveTimer.Stop(); };
            FormClosed+=delegate { liveTimer.Dispose(); };
            Controls.AddRange(new Control[] { head, note, panel, waiting, other, back, keys, restart, quit,liveLabel,area,mark,learn });
            ClientSize = new Size(680, by + 34 + 26);
            KeyDown += delegate(object sender, KeyEventArgs e) { if ((e.KeyCode == Keys.Escape || e.KeyCode == Keys.F1) && Back != null) Back(); };
            Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
            Count();
        }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "Foxhound", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void Count()
        {
            int n = panel.WaitingForRestart();
            waiting.Text = n == 0 ? "" : n == 1 ? "1 changed setting takes effect after a restart of the game." : n + " changed settings take effect after a restart of the game.";
        }

        public void Refill() { panel.Fill(); Count(); }
    }

    class MainForm : ScaledForm
    {
        readonly Store store = Store.Load();
        readonly Card card = Card.Detect();
        readonly string here = Path.GetDirectoryName(Application.ExecutablePath);
        readonly TextBox gameBox, buildBox, streamlineBox, cacheBox, extraBox;
        SessionTrace trace;
        LiveSceneMetrics scene;
        readonly Label status;
        readonly OptionsPanel panel;
        readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();

        LoadingForm loading;
        MenuForm menu;
        Process game;          // the running title
        Process tool;          // a preparing tool
        volatile bool cancelled;
        volatile bool skippedWarm;
        StreamWriter log;
        string logPath = "";
        IntPtr window = IntPtr.Zero;
        bool quitting;

        string Victory { get { return Path.Combine(here, Settings.Diag(store) ? "victory-diag.exe" : "victory.exe"); } }

        readonly bool playAtOnce;
        readonly bool prepareOnly;
        readonly bool studioBridge;
        bool prepareOnlySession;

        // Arguments: --game <folder or executable> sets the game folder; --play starts at once
        // with the saved settings (for a shortcut that skips this window); --prepare translates the
        // shaders and compiles the pipelines with the saved settings, then closes without starting
        // the game.
        public MainForm(string[] args)
        {
            for (int n = 0; n < args.Length; n++)
            {
                if (args[n] == "--studio") studioBridge = true;
                else if (args[n] == "--play") playAtOnce = true;
                else if (args[n] == "--prepare") { playAtOnce = true; prepareOnly = true; }
                else if (args[n] == "--game" && n + 1 < args.Length)
                {
                    string given = args[++n];
                    string exe = File.Exists(given) ? given : Directory.Exists(given) ? Settings.FindExecutable(given) : null;
                    if (exe != null) { store.Set("game_exe", Path.GetFullPath(exe)); store.Set("game_dir_import", Path.GetDirectoryName(Path.GetFullPath(exe))); store.Save(); }
                }
            }
            Text = "VI Adaptive Engine | Vice City Edition";
            FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen; BackColor=Theme.Back; AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(1070,730);
            Panel rail=new Panel(); rail.BackColor=Color.FromArgb(23,22,34); rail.Bounds=new Rectangle(0,0,200,730);
            Controls.Add(rail);
            Label brand=Theme.Label("VI / ADAPTIVE",Theme.Head,Theme.Accent); brand.Location=new Point(18,28); rail.Controls.Add(brand);
            Label edition=Theme.Label("VICE CITY EDITION",Theme.Small,Theme.Dim); edition.Location=new Point(20,62); rail.Controls.Add(edition);
            string[] names={"Accueil","Bibliotheque","Performances","Manettes","Diagnostics"};
            Panel[] pages=new Panel[names.Length]; Button[] tabs=new Button[names.Length];
            for(int i=0;i<names.Length;i++) {
                int index=i;
                pages[i]=new Panel(); pages[i].Bounds=new Rectangle(220,16,830,630); pages[i].BackColor=Theme.Back;
                pages[i].AutoScroll=true; pages[i].Visible=false; Controls.Add(pages[i]);
                tabs[i]=Theme.Button(names[i],false); tabs[i].Bounds=new Rectangle(16,112+i*54,168,44);
                tabs[i].Click+=delegate { for(int j=0;j<pages.Length;j++) { pages[j].Visible=j==index; tabs[j].ForeColor=j==index?Theme.Accent:Theme.Text; tabs[j].Invalidate(); } };
                rail.Controls.Add(tabs[i]);
            }
            Label hardware=Theme.Label("MOTEUR LOCAL\nFoxhound / VIctory\nWindows x64\nVersion 0.9",Theme.Small,Theme.Dim);
            hardware.Location=new Point(20,590); rail.Controls.Add(hardware);
            Panel home=pages[0], library=pages[1], perf=pages[2], pad=pages[3], diagnostics=pages[4];
            Heading(home,"GRAND THEFT AUTO VI","Ton espace de jeu / compatibilite Windows");
            ViceBanner banner=new ViceBanner(); banner.Bounds=new Rectangle(0,68,806,266); home.Controls.Add(banner);
            banner.SetImage(store.Get("banner_image","")); banner.Cursor=Cursors.Hand;
            banner.Click+=delegate { using(OpenFileDialog d=new OpenFileDialog()) { d.Title="Image locale"; d.Filter="Images|*.jpg;*.jpeg;*.png;*.bmp"; if(d.ShowDialog(this)==DialogResult.OK && banner.SetImage(d.FileName)){store.Set("banner_image",d.FileName);store.Save();} } };
            banner.MouseUp+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Right){banner.SetImage("");store.Set("banner_image","");store.Save();}};
            Label imageHint=Theme.Label("Clique sur la banniere pour choisir une image locale de GTA VI.",Theme.Small,Theme.Dim);
            imageHint.Location=new Point(0,344); home.Controls.Add(imageHint);
            Tile(home,0,382,256,"GPU",card.Name,card.Gb>0?card.Gb.ToString("0.#")+" Gio VRAM":"Budget automatique");
            Tile(home,275,382,256,"MEMOIRE",MemoryCheck.RamGb().ToString("0.#")+" Gio RAM","Protection de la memoire");
            Tile(home,550,382,256,"ANTI-STUTTER","Moteur V0.9","F1 : Live Studio en jeu");
            Label first=Theme.Label("Premier lancement ? Configure les deux dossiers dans Bibliotheque.",Theme.Body,Theme.Dim); first.Location=new Point(0,500); home.Controls.Add(first);
            Button lib=Theme.Button("Configurer mes fichiers",false);lib.Bounds=new Rectangle(0,538,260,44);lib.Click+=delegate{tabs[1].PerformClick();};home.Controls.Add(lib);
            Button optim=Theme.Button("Reglages de performances",false);optim.Bounds=new Rectangle(275,538,260,44);optim.Click+=delegate{tabs[2].PerformClick();};home.Controls.Add(optim);

            Heading(library,"BIBLIOTHEQUE","Importe une fois tes fichiers compatibles. Les chemins sont memorises.");
            const int w=790, x=8;
            buildBox=PathRow(library,"Build Xbox",x,102,w,PickBuild);
            buildBox.AllowDrop=true;
            buildBox.DragEnter+=delegate(object sender,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            buildBox.DragDrop+=delegate(object sender,DragEventArgs e){string[] f=(string[])e.Data.GetData(DataFormats.FileDrop);if(f.Length==1)SetBuild(f[0]);};
            gameBox=PathRow(library,"Dossier du jeu",x,184,w,PickGame);
            gameBox.AllowDrop=true;
            gameBox.DragEnter+=delegate(object sender,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            gameBox.DragDrop+=delegate(object sender,DragEventArgs e){string[] f=(string[])e.Data.GetData(DataFormats.FileDrop);if(f.Length==1&&Directory.Exists(f[0]))SetGameFolder(f[0]);};
            streamlineBox=PathRow(library,"NVIDIA Streamline",x,266,w,PickStreamline);
            cacheBox=PathRow(library,"Cache local",x,348,w,PickCache);
            Label libraryNote=Theme.Label("Le build et les ressources doivent correspondre. Aucun fichier du jeu n'est inclus.",Theme.Body,Theme.Dim);libraryNote.Location=new Point(x,440);library.Controls.Add(libraryNote);

            Heading(perf,"PERFORMANCES","Graphismes, fluidite, ressources et reglages experimentaux.");
            if(!store.Has("resolution")&&card.Gb>0&&card.Gb<11)store.Set("resolution","1080");
            if(!store.Has("dlss")&&Settings.StreamlineDir(store).Length==0)FindStreamline();
            Button recommend=Theme.Button("Reglages recommandes",true);recommend.Bounds=new Rectangle(0,68,250,42);
            perf.Controls.Add(recommend);
            panel=new OptionsPanel(store,card,false,790);panel.Location=new Point(0,128);perf.Controls.Add(panel);
            recommend.Click+=delegate{if(Recommended.Ask(this,store,card,false)){panel.Fill();status.Text="Reglages recommandes appliques.";}};
            int y=128+panel.Height+16;
            Label extraLabel=Theme.Label("Options avancees / VICTORY_",Theme.Body,Theme.Dim);extraLabel.Location=new Point(0,y);perf.Controls.Add(extraLabel);
            extraBox=new TextBox();extraBox.Multiline=true;extraBox.ScrollBars=ScrollBars.Vertical;extraBox.BackColor=Theme.Panel;extraBox.ForeColor=Theme.Text;extraBox.BorderStyle=BorderStyle.FixedSingle;
            extraBox.Font=Scaling.Font("Consolas",10f);extraBox.Bounds=new Rectangle(0,y+30,790,82);
            extraBox.Text=store.Get("extra","").Replace("\n","\r\n");
            extraBox.Leave+=delegate{store.Set("extra",extraBox.Text.Replace("\r",""));store.Save();};perf.Controls.Add(extraBox);

            Heading(pad,"MANETTES","Xbox XInput et manettes PlayStation compatibles avec le moteur.");
            Label padState=Theme.Label("Recherche de manettes XInput...",Theme.Head,Theme.Text);padState.Location=new Point(0,92);pad.Controls.Add(padState);
            Label padValues=Theme.Label("",Theme.Body,Theme.Dim);padValues.Location=new Point(0,140);pad.Controls.Add(padValues);
            Label padNote=Theme.Label("Xbox : USB / Bluetooth selon le modele.\nDualShock 4, DualSense et Edge : prise en charge HID par Foxhound.\nLe test ci-dessus concerne XInput uniquement, pas le HID PlayStation.",Theme.Body,Theme.Dim);padNote.Location=new Point(0,230);pad.Controls.Add(padNote);
            Button test=Theme.Button("Test Windows des manettes",false);test.Bounds=new Rectangle(0,332,260,44);test.Click+=delegate{try{Process.Start("control.exe","joy.cpl");}catch(Exception e){status.Text=e.Message;}};pad.Controls.Add(test);
            Button keys=Theme.Button("Clavier / souris et sensibilite",false);keys.Bounds=new Rectangle(275,332,270,44);keys.Click+=delegate{using(ControlsForm f=new ControlsForm(false))f.ShowDialog(this);};pad.Controls.Add(keys);
            System.Windows.Forms.Timer padTimer=new System.Windows.Forms.Timer();padTimer.Interval=250;
            padTimer.Tick+=delegate{if(pad.Visible&&Visible)PadStatus.Read(padState,padValues);};
            pad.VisibleChanged+=delegate{if(pad.Visible&&Visible){PadStatus.Read(padState,padValues);padTimer.Start();}else padTimer.Stop();};
            FormClosed+=delegate{padTimer.Dispose();};

            Heading(diagnostics,"DIAGNOSTICS","Prepare le cache, consulte les journaux et exporte une session.");
            Button prepare=Theme.Button("Preparer les shaders",true);prepare.Bounds=new Rectangle(0,90,260,48);prepare.Click+=delegate{Play(true);};diagnostics.Controls.Add(prepare);
            Button shortcut=Theme.Button("Exporter les logs (ZIP)",false);shortcut.Bounds=new Rectangle(0,160,260,44);shortcut.Click+=delegate{ExportLogs();};diagnostics.Controls.Add(shortcut);
            Button logs=Theme.Button("Ouvrir les journaux",false);logs.Bounds=new Rectangle(275,160,260,44);logs.Click+=delegate{Directory.CreateDirectory(Store.LogDir);Process.Start("explorer.exe","\""+Store.LogDir+"\"");};diagnostics.Controls.Add(logs);
            Label diagNote=Theme.Label("En jeu, F1 ouvre le Live Studio.\nLes journaux restent locaux. Verifie le ZIP avant de le partager.",Theme.Body,Theme.Dim);diagNote.Location=new Point(0,240);diagnostics.Controls.Add(diagNote);
            status=new Label();status.Font=Theme.Small;status.ForeColor=Theme.Accent;status.Bounds=new Rectangle(220,664,530,48);Controls.Add(status);
            Button play=Theme.Button("JOUER  >",true);play.Bounds=new Rectangle(770,657,280,56);play.Click+=delegate{Play();};Controls.Add(play);
            AcceptButton=play;
            tabs[0].PerformClick();
            watch.Interval = 40;
            watch.Tick += delegate { Watch(); };
            Shown += delegate { FirstStart(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                store.Set("extra", extraBox.Text.Replace("\r", ""));
                store.Save();
                if (game != null && !quitting) { e.Cancel = true; Hide(); }
            };
            ShowPaths();
            panel.Fill();
        }

        static void Heading(Panel p,string title,string sub) {
            Label a=Theme.Label(title,Theme.Head,Theme.Text);a.Location=new Point(0,0);p.Controls.Add(a);
            Label b=Theme.Label(sub,Theme.Body,Theme.Dim);b.Location=new Point(0,36);p.Controls.Add(b);
        }
        static void Tile(Panel p,int x,int y,int width,string title,string value,string sub) {
            Panel c=new Panel();c.BackColor=Theme.Panel;c.Bounds=new Rectangle(x,y,width,106);p.Controls.Add(c);
            Label a=Theme.Label(title,Theme.Small,Theme.Accent);a.Location=new Point(14,12);c.Controls.Add(a);
            Label b=new Label();b.Font=Theme.Body;b.ForeColor=Theme.Text;b.Location=new Point(14,34);b.Size=new Size(width-28,32);b.Text=value;c.Controls.Add(b);
            Label d=Theme.Label(sub,Theme.Small,Theme.Dim);d.Location=new Point(14,78);c.Controls.Add(d);
        }

        void ExportLogs()
        {
            try
            {
                Directory.CreateDirectory(Store.LogDir);
                string[] files = Directory.GetFiles(Store.LogDir, "foxhound-*.log");
                Array.Sort(files, StringComparer.Ordinal);
                string latest = files.Length == 0 ? null : files[files.Length-1];
                if (latest == null && !File.Exists(Path.Combine(Store.LogDir,"prepare.log")) && !File.Exists(Path.Combine(Store.LogDir,"launcher-errors.log"))) { status.Text = "Aucun journal pour le moment."; return; }
                if (MessageBox.Show(this, "Exporter les journaux de la derniere partie et de la preparation ? Ils peuvent contenir des chemins locaux. Verifie le ZIP avant de le partager. Aucun fichier du jeu, cache, capture ou dump ne sera inclus.", "Diagnostics", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                using (SaveFileDialog d = new SaveFileDialog())
                {
                    d.Filter = "ZIP (*.zip)|*.zip"; d.FileName = "VI-Adaptive-diagnostics-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".zip";
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string temporary = d.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        using (FileStream f = new FileStream(temporary, FileMode.CreateNew))
                        using (var z = new System.IO.Compression.ZipArchive(f, System.IO.Compression.ZipArchiveMode.Create))
                        {
                            string[] inputs = { latest, latest==null?null:Path.ChangeExtension(latest,"telemetry.csv"), latest==null?null:Path.ChangeExtension(latest,"session.txt"), latest==null?null:Path.ChangeExtension(latest,"gpu.csv"), latest==null?null:Path.ChangeExtension(latest,"zones.csv"), Path.Combine(Store.LogDir,"prepare.log"), Path.Combine(Store.LogDir,"launcher-errors.log"), Path.Combine(Store.LogDir,"get-d3d12.log") };
                            foreach(string input in inputs)
                            {
                                if(string.IsNullOrEmpty(input) || !File.Exists(input)) continue;
                                var entry = z.CreateEntry(Path.GetFileName(input), System.IO.Compression.CompressionLevel.Fastest);
                                using(var dest = entry.Open()) using(var source = new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) source.CopyTo(dest);
                            }
                        }
                        if(File.Exists(d.FileName)) File.Replace(temporary,d.FileName,null); else File.Move(temporary,d.FileName);
                    }
                    finally { if(File.Exists(temporary)) File.Delete(temporary); }
                    status.Text = "ZIP de diagnostic cree. Verifie-le avant partage.";
                }
            }
            catch(Exception e) { status.Text = "Export impossible : " + e.Message; }
        }

        TextBox PathRow(Panel parent, string label, int x, int y, int w, Action pick)
        {
            Label l = Theme.Label(label, Theme.Body, Theme.Text);
            l.Location = new Point(x, y);
            TextBox t = new TextBox();
            t.ReadOnly = true; t.BackColor = Theme.Panel; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = Theme.Body;
            t.Location = new Point(x, y + 28); t.Width = w - 146;
            Button b = Theme.Button("Parcourir", false);
            b.Location = new Point(x + w - 132, y + 22); b.Size = new Size(132, 38);
            b.Click += delegate { pick(); };
            parent.Controls.AddRange(new Control[] { l, t, b });
            return t;
        }

        void ShowPaths()
        {
            string exe = store.Get("game_exe", "");
            buildBox.Text = exe.Length > 0 ? exe : "(a selectionner)";
            gameBox.Text = store.Get("game_dir_import", exe.Length > 0 ? Path.GetDirectoryName(exe) : "(a selectionner)");
            string sl = Settings.StreamlineDir(store);
            streamlineBox.Text = sl.Length > 0 ? sl : "(not set: no DLSS)";
            string cache = Settings.CacheDir(store);
            cacheBox.Text = cache.Length > 0 ? cache : "(default: " + Settings.DefaultCacheDir + ")";
        }

        void FirstStart()
        {
            if (!File.Exists(Victory))
            {
                status.Text = "victory.exe is not beside this launcher. Keep the files of the release together.";
                return;
            }
            string exe = store.Get("game_exe", "");
            if (exe.Length == 0 || !File.Exists(exe))
            {
                status.Text = "Selectionne le build Xbox et le dossier des ressources, puis JOUER.";
            }
            if (!studioBridge && store.Get("shortcut_made", "0") != "1" && File.Exists(store.Get("game_exe", "")))
            {
                if (MakeShortcut()) status.Text = "A shortcut to this launcher was put on the desktop.";
                store.Set("shortcut_made", "1");
                store.Save();
            }
            // Once, at the first start that has a game folder: this PC is looked at and settings are proposed
            // (not when a shortcut starts the game at once).
            if (!playAtOnce && store.Get("recommended_asked", "0") != "1" && File.Exists(store.Get("game_exe", "")))
            {
                store.Set("recommended_asked", "1");
                store.Save();
                if (Recommended.Ask(this, store, card, true)) { panel.Fill(); status.Text = "The recommended settings are set."; }
            }
            if (studioBridge) {
                Hide();
                if (File.Exists(store.Get("game_exe", ""))) Play();
                if (loading == null && game == null) BridgeExit("Preparation ou lancement annule / non disponible.", 1);
                return;
            }
            if (playAtOnce && File.Exists(store.Get("game_exe", ""))) Play();
        }

        void SetBuild(string path)
        {
            if (Directory.Exists(path)) path = Settings.FindExecutable(path);
            if (string.IsNullOrEmpty(path) || !File.Exists(path) || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            { status.Text = "Build introuvable ou ambigu. Selectionne le fichier EXE exact."; return; }
            store.Set("game_exe", Path.GetFullPath(path)); store.Save(); ShowPaths();
            status.Text = "Build enregistre. Le moteur verifiera sa compatibilite.";
        }

        void PickBuild()
        {
            DialogResult choice = MessageBox.Show(this, "Selectionner le dossier du build ? Oui = dossier, Non = fichier EXE, Annuler = retour.", "Build Xbox", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Cancel) return;
            if (choice == DialogResult.Yes)
            {
                using(FolderBrowserDialog folder = new FolderBrowserDialog()) { folder.ShowNewFolderButton=false; if(folder.ShowDialog(this)==DialogResult.OK) SetBuild(folder.SelectedPath); }
                return;
            }
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Executable (*.exe)|*.exe"; d.CheckFileExists = true;
                if (d.ShowDialog(this) == DialogResult.OK) SetBuild(d.FileName);
            }
        }

        void PickGame()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Dossier complet des ressources de ta copie du jeu.";
                d.ShowNewFolderButton = false;
                string now = store.Get("game_dir_import", "");
                if (Directory.Exists(now)) d.SelectedPath = now;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                SetGameFolder(d.SelectedPath);
            }
        }

        void SetGameFolder(string folder)
        {
            store.Set("game_dir_import", Path.GetFullPath(folder));
            store.Save(); ShowPaths(); status.Text = "Dossier de ressources enregistre.";
        }

        static string HashFile(string path)
        {
            using (var h = System.Security.Cryptography.SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "");
        }

        string ResolveBuild()
        {
            string source = store.Get("game_exe", "");
            if (!File.Exists(source)) { PickBuild(); source = store.Get("game_exe", ""); }
            if (!File.Exists(source)) return null;
            string folder = store.Get("game_dir_import", "");
            if (!Directory.Exists(folder)) { PickGame(); folder = store.Get("game_dir_import", ""); }
            if (!Directory.Exists(folder)) return null;
            string dest = Path.Combine(Path.GetFullPath(folder), Path.GetFileName(source));
            if (string.Equals(Path.GetFullPath(source), dest, StringComparison.OrdinalIgnoreCase)) return dest;
            if (File.Exists(dest))
            {
                if (new FileInfo(source).Length == new FileInfo(dest).Length && HashFile(source) == HashFile(dest)) { store.Set("game_exe",dest); store.Save(); ShowPaths(); return dest; }
                throw new IOException("Un EXE different existe deja dans le dossier du jeu. Aucun fichier ne sera ecrase.");
            }
            if (MessageBox.Show(this, "Foxhound exige les ressources a cote du build. Copier cet EXE dans le dossier du jeu ?\n" + dest,
                "Import local", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;
            string temporary = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.Copy(source, temporary, false); File.Move(temporary, dest); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            store.Set("game_exe",dest); store.Save(); ShowPaths();
            return dest;
        }

        // The folder of sl.interposer.dll: the folder given, or below it (an SDK's bin\x64).
        static string InterposerFolder(string folder, int depth)
        {
            try
            {
                if (File.Exists(Path.Combine(folder, "sl.interposer.dll"))) return folder;
                if (depth == 0) return null;
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    string name = Path.GetFileName(sub).ToLowerInvariant();
                    if (name == "development" || name == "arm64" || name == "x86") continue;   // unsigned or other builds
                    string found = InterposerFolder(sub, depth - 1);
                    if (found != null) return found;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        void FindStreamline()
        {
            foreach (string guess in new string[] { Environment.GetEnvironmentVariable("VICTORY_STREAMLINE_DIR"), Path.Combine(here, "streamline") })
            {
                if (string.IsNullOrEmpty(guess) || !Directory.Exists(guess)) continue;
                string found = InterposerFolder(guess, 3);
                if (found != null) { store.Set("streamline_dir", found); return; }
            }
            if (!store.Has("dlss")) store.Set("dlss", "off");
        }

        // The folder of the translated shaders and pipelines (several GB): another drive when C: is full.
        void PickCache()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "A folder for Foxhound's caches (translated shaders, pipelines: several GB). They are made again there on the next start (once). The old folder (" + Settings.DefaultCacheDir + " unless changed before) can then be deleted by hand. Choose the default folder to go back.";
                d.ShowNewFolderButton = true;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string chosen = Path.GetFullPath(d.SelectedPath);
                bool isDefault = string.Equals(chosen.TrimEnd(Path.DirectorySeparatorChar), Settings.DefaultCacheDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
                store.Set("cache_dir", isDefault ? "" : chosen);
                store.Save();
                ShowPaths();
            }
        }

        void PickStreamline()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "The folder of NVIDIA's Streamline SDK (the one you downloaded from NVIDIA and unpacked; its bin\\x64 holds sl.interposer.dll).";
                d.ShowNewFolderButton = false;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string found = InterposerFolder(d.SelectedPath, 3);
                if (found == null)
                {
                    MessageBox.Show(this, "No sl.interposer.dll in that folder or below it.", "Foxhound", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                store.Set("streamline_dir", found);
                if (store.Get("dlss", "off") == "off") store.Set("dlss", "balanced");
                store.Save();
                ShowPaths();
                panel.Fill();
            }
        }

        bool MakeShortcut()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Foxhound.lnk");
                IShellLinkW link = (IShellLinkW)new ShellLinkObject();
                link.SetPath(Application.ExecutablePath);
                link.SetWorkingDirectory(here);
                link.SetDescription("Foxhound launcher");
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, false);
                return true;
            }
            catch (Exception) { return false; }
        }

        // ---- preparing and starting ----

        void Play(bool only = false)
        {
            if (game != null || loading != null) return;
            store.Set("extra", extraBox.Text.Replace("\r", ""));
            store.Save();
            if (!File.Exists(Victory)) { status.Text = "victory.exe is not beside this launcher."; return; }
            string exe;
            try { exe = ResolveBuild(); } catch (Exception e) { status.Text = e.Message; return; }
            if (exe == null) return;
            if (store.Get("recommended_asked", "0") != "1") { Recommended.Ask(this,store,card,true); store.Set("recommended_asked","1"); store.Save(); panel.Fill(); }
            string memory = MemoryCheck.Warning();
            if (memory != null && MessageBox.Show(this, memory, "Foxhound", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            bool fetchD3d12 = D3d12Check.Missing(here);
            if (fetchD3d12 && MessageBox.Show(this, D3d12Check.Question, "Foxhound", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                status.Text = "On Windows 10 the game needs Microsoft's Direct3D 12 runtime beside victory.exe.";
                return;
            }
            Dictionary<string, string> env = Settings.Environment_(store, card);
            env["VICTORY_GAME_DIR"] = Path.GetDirectoryName(exe);
            string console = Settings.SeriesS(store) ? "series-s" : "series-x";
            prepareOnlySession = only || prepareOnly;
            cancelled = false;
            skippedWarm = false;
            loading = new LoadingForm();
            loading.Skipped += delegate { skippedWarm = true; EndProcess(tool); };
            loading.Cancelled += delegate { cancelled = true; EndProcess(tool); EndProcess(game); };
            loading.Show();
            Hide();
            Thread t = new Thread(delegate() { Prepare(exe, console, env, fetchD3d12); });
            t.IsBackground = true;
            t.Start();
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        void Stage(string stage, string detail, int done, int total)
        {
            Ui(delegate { if (loading != null) loading.Show_(stage, detail, done, total); });
        }

        // (Worker thread.) Shaders, pipelines, then the title.
        void Prepare(string exe, string console, Dictionary<string, string> env, bool fetchD3d12)
        {
            try
            {
                Directory.CreateDirectory(Store.LogDir);
                if (fetchD3d12)
                {
                    Stage("Fetching Microsoft's Direct3D 12 runtime", "Windows 10 needs it: about 20 MB from nuget.org, once.", -1, 0);
                    int got = RunTool("get-d3d12", env, Path.Combine(Store.LogDir, "get-d3d12.log"), delegate(string line) { });
                    if (cancelled) { Ui(delegate { BackToLauncher("Cancelled."); }); return; }
                    if (got != 0 || D3d12Check.Missing(here)) { Ui(delegate { BackToLauncher("Microsoft's Direct3D 12 runtime could not be fetched (see get-d3d12.log under Logs)."); }); return; }
                }
                Dictionary<string, string> toolEnv = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
                // The tools cannot ask the card as a run does: NVIDIA and Intel cards run waves of
                // 32 lanes, AMD cards the console's 64.
                if (!card.Amd) toolEnv["VICTORY_HOST_WAVE"] = "32";
                FileInfo layer = new FileInfo(Victory);
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, string> p in toolEnv)
                    if (Array.IndexOf(Settings.NotOfShaders, p.Key.ToUpperInvariant()) < 0) parts.Add(p.Key + "=" + p.Value);
                parts.Sort(StringComparer.Ordinal);
                FileInfo title = new FileInfo(exe);
                string stamp = layer.Length + " " + layer.LastWriteTimeUtc.Ticks + " " + title.Length + " " + title.LastWriteTimeUtc.Ticks + " " + Path.GetDirectoryName(exe) + " " + string.Join(" ", parts.ToArray());
                string stampFile = Path.Combine(Store.Dir, "prepared.txt");
                string before = File.Exists(stampFile) ? File.ReadAllText(stampFile) : "";
                string prepLog = Path.Combine(Store.LogDir, "prepare.log");
                File.WriteAllText(prepLog, "");
                int shaderJobs=MemoryCheck.PreparationJobs(false);
                File.AppendAllText(prepLog, "# UTC "+DateTime.UtcNow.ToString("o")+" shader_jobs="+shaderJobs+" logical_cpu="+Environment.ProcessorCount+" RAM_GiB="+MemoryCheck.RamGb().ToString("0.0", CultureInfo.InvariantCulture)+"\n");
                DateTime began = DateTime.Now;
                string cacheRoot = Settings.CacheDir(store);
                if (cacheRoot.Length == 0) cacheRoot = Settings.DefaultCacheDir;
                string shaderDir = Path.Combine(cacheRoot,"shaders");
                if (before != stamp || !Directory.Exists(shaderDir) || Directory.GetFileSystemEntries(shaderDir).Length == 0)
                {
                    int total = 0;
                    int.TryParse(store.Get("shader_total", "0"), out total);
                    // The supported build has 25,758 (before a first pass has counted them here).
                    if (total == 0) total = 25758;
                    int last = 0;
                    Stage("Translating the title's shaders", "Once per version of Foxhound and set of switches: a few minutes.", -1, 0);
                    int code = RunTool("shaders --jobs " + shaderJobs.ToString(CultureInfo.InvariantCulture) + " \"" + Path.GetDirectoryName(exe) + "\"", toolEnv, prepLog, delegate(string line)
                    {
                        Match m = Regex.Match(line, @"^(\d+) shaders in the cache");
                        if (!m.Success) return;
                        last = int.Parse(m.Groups[1].Value);
                        Stage("Translating the title's shaders", string.Format("{0:N0} shaders done, {1:0} s. Once per version of Foxhound and set of switches.", last, (DateTime.Now - began).TotalSeconds), last, total);
                    });
                    if (cancelled) { Ui(delegate { BackToLauncher("Cancelled."); }); return; }
                    if (code != 0 || last == 0) { Ui(delegate { BackToLauncher("Aucun shader exploitable ou preparation en echec. Verifie les ressources et prepare.log."); }); return; }
                    File.WriteAllText(stampFile, stamp);
                    if (last > 0) { int t = last; Ui(delegate { store.Set("shader_total", t.ToString()); store.Save(); }); }
                }
                began = DateTime.Now;
                Stage("Compiling pipelines", "Those earlier runs asked for. Seconds; much longer after an update of Foxhound or of the graphics driver.", -1, 0);
                int known = -1;
                Ui(delegate { if (loading != null) loading.CanSkip(true); });
                int warmJobs=MemoryCheck.PreparationJobs(true);
                File.AppendAllText(prepLog,"# UTC "+DateTime.UtcNow.ToString("o")+" pipeline_jobs="+warmJobs+"\n");
                int warmExit = RunTool("warm --jobs "+warmJobs.ToString(CultureInfo.InvariantCulture), toolEnv, prepLog, delegate(string line)
                {
                    Match k = Regex.Match(line, @"^(\d+) pipelines known");
                    if (k.Success) known = int.Parse(k.Groups[1].Value);
                    Match m = Regex.Match(line, @"^(\d+) of (\d+), ");
                    if (!m.Success) return;
                    int done = int.Parse(m.Groups[1].Value), all = int.Parse(m.Groups[2].Value);
                    double spent = (DateTime.Now - began).TotalSeconds;
                    double left = done > 0 ? spent * (all - done) / done : 0;
                    string rest = left >= 90 ? string.Format("about {0:0} minutes left", left / 60) : string.Format("about {0:0} s left", left);
                    string slow = left >= 600 ? " The graphics driver is compiling them anew (after an update, or the first time from this folder). Skip starts the game now; they are then compiled as scenes need them, with a slow picture at first." : "";
                    Stage("Compiling pipelines", string.Format("{0:N0} of {1:N0}, {2}.", done, all, rest) + slow, done, all);
                });
                Ui(delegate { if (loading != null) loading.CanSkip(false); });
                if (cancelled) { Ui(delegate { BackToLauncher("Cancelled."); }); return; }
                if(warmExit != 0 && !skippedWarm) { Ui(delegate { BackToLauncher("Preparation des pipelines en echec. Voir prepare.log."); }); return; }
                if (prepareOnlySession)
                {
                    Ui(delegate { if (prepareOnly) { if (loading != null) { loading.Close(); loading = null; } if(studioBridge) BridgeExit(skippedWarm ? "Shaders traduits; warmup interrompu." : "Preparation terminee.",skippedWarm?2:0); else Application.Exit(); } else BackToLauncher(skippedWarm ? "Shaders traduits. Preparation des pipelines interrompue." : "Preparation terminee. Tu peux lancer le jeu."); });
                    return;
                }
                Stage("Starting the title", known == 0
                    ? "First run on this PC: every scene compiles its pipelines the first time it is shown. The first scene keeps the loading picture while they are made (up to two minutes); later ones can be slow and miss objects for about a minute. This is remembered; the next start compiles them here, ahead. F1 while playing: settings."
                    : "The window appears in about half a minute. F1 while playing: settings, restart, quit.", -1, 0);
                Ui(delegate { Start(exe, console, env); });
            }
            catch (Exception e)
            {
                string text = e.Message;
                SessionTrace.LauncherFault(e);
                Ui(delegate { BackToLauncher("Could not prepare: " + text); });
            }
        }

        static ProcessStartInfo Info(string exe, string arguments, string folder, Dictionary<string, string> env)
        {
            ProcessStartInfo i = new ProcessStartInfo(exe, arguments);
            i.UseShellExecute = false; i.CreateNoWindow = true;
            i.RedirectStandardOutput = true; i.RedirectStandardError = true;
            i.StandardOutputEncoding = Encoding.UTF8; i.StandardErrorEncoding = Encoding.UTF8;
            i.WorkingDirectory = folder;
            // Switches left over in this session do not reach the run.
            List<string> old = new List<string>();
            foreach (System.Collections.DictionaryEntry e in i.EnvironmentVariables)
                if (e.Key.ToString().StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) old.Add(e.Key.ToString());
            foreach (string k in old) i.EnvironmentVariables.Remove(k);
            foreach (KeyValuePair<string, string> p in env) i.EnvironmentVariables[p.Key] = p.Value;
            return i;
        }

        int RunTool(string arguments, Dictionary<string, string> env, string logFile, Action<string> line)
        {
            object gate = new object();
            using (StreamWriter w = new StreamWriter(logFile, true, new UTF8Encoding(false)))
            using (Process p = new Process())
            {
                w.AutoFlush = true;
                p.StartInfo = Info(Victory, arguments, here, env);
                DataReceivedEventHandler on = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (gate) { w.WriteLine(e.Data); }
                    line(e.Data);
                };
                p.OutputDataReceived += on;
                p.ErrorDataReceived += on;
                lock (gate) { w.WriteLine("# UTC "+DateTime.UtcNow.ToString("o")+" > victory.exe " + arguments); }
                p.Start();
                tool = p;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.WaitForExit();
                tool = null;
                lock(gate) { w.WriteLine("# UTC "+DateTime.UtcNow.ToString("o")+" exit="+p.ExitCode); }
                return p.ExitCode;
            }
        }

        // Ends a tool or the game. The processes `victory warm` starts end by themselves at their
        // next line once the one that started them is gone.
        static void EndProcess(Process p)
        {
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                p.Kill();
                p.WaitForExit(5000);
            }
            catch (Exception) { }
        }

        void Start(string exe, string console, Dictionary<string, string> env)
        {
            if (cancelled) { BackToLauncher("Cancelled."); return; }
            try
            {
                // The last 8 logs are kept.
                string[] old = Directory.GetFiles(Store.LogDir, "foxhound-*.log");
                Array.Sort(old, StringComparer.Ordinal);
                for (int n = 0; n < old.Length - 7; n++) { try { File.Delete(old[n]); foreach(string ext in new string[]{"telemetry.csv","session.txt","gpu.csv","zones.csv"}) File.Delete(Path.ChangeExtension(old[n],ext)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                // A capture trigger left by an earlier run (the layer watches the file and does not remove it) would
                // capture this run's first frame, and a run takes one capture: F2 then did nothing (2026-11-29).
                try { File.Delete(Path.Combine(Settings.CaptureDir, "go")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                logPath = Path.Combine(Store.LogDir, "foxhound-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".log");
                log = new StreamWriter(logPath, false, new UTF8Encoding(false));
                log.AutoFlush = true;
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, string> p in env) if (p.Key != "VICTORY_GAME_DIR") parts.Add(p.Key + "=" + p.Value);
                parts.Sort(StringComparer.Ordinal);
                log.WriteLine("# session UTC=" + DateTime.UtcNow.ToString("o"));
                log.WriteLine("# dx_profile=" + store.Get("dx_profile", "standard") + " dx_background=" + store.Get("dx_background", "default"));
                log.WriteLine("# launcher " + Application.ProductVersion + "; card: " + card.Name + string.Format(" {0:0.#} GB", card.Gb) + "; console=" + console + "; display=" + store.Get("display", "fullscreen") + "; switches: " + string.Join(" ", parts.ToArray()));
                Process p2 = new Process();
                p2.StartInfo = Info(Victory, "run \"" + exe + "\" --console " + console + " --execute", here, env);
                StreamWriter w = log;
                LiveSceneMetrics currentScene = new LiveSceneMetrics(logPath);
                scene = currentScene;
                DataReceivedEventHandler on = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    if (e.Data.StartsWith("victory-key ", StringComparison.Ordinal))
                    {
                        string key = e.Data.Substring(12).Trim();
                        Ui(delegate { GameKey(key); });
                    }
                    lock (w) { try { w.WriteLine(e.Data); } catch (ObjectDisposedException) { } }
                    currentScene.Observe(e.Data);
                };
                p2.OutputDataReceived += on;
                p2.ErrorDataReceived += on;
                p2.Start();
                p2.BeginOutputReadLine(); p2.BeginErrorReadLine();
                game = p2;
                try { trace = new SessionTrace(logPath, game, card.Name, card.Gb, exe, Victory); } catch (Exception te) { lock(w) { w.WriteLine("# telemetry unavailable: " + te.Message); } }
                SetPriority();
                window = IntPtr.Zero;
                watch.Start();
            }
            catch (Exception e)
            {
                SessionTrace.LauncherFault(e);
                BackToLauncher("The title could not be started: " + e.Message);
            }
        }

        void BackToLauncher(string text)
        {
            int bridgeCode=1;
            try { if(game!=null && game.HasExited) bridgeCode=game.ExitCode; } catch(Exception) {}
            watch.Stop();
            if (trace != null) { trace.Finish(game, text); trace = null; }
            if(scene!=null) { scene.Flush(); scene=null; }
            if (loading != null) { loading.Close(); loading = null; }
            if (menu != null) { menu.Close(); menu = null; }
            if (game != null) { try { game.Dispose(); } catch (Exception) { } game = null; }
            if (log != null) { lock (log) { log.Dispose(); } log = null; }
            window = IntPtr.Zero;
            status.Text = text;
            if(studioBridge) { BridgeExit(text, bridgeCode); return; }
            panel.Fill();
            Show();
            Activate();
        }

        void BridgeExit(string message, int code) {
            try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(Path.Combine(Store.Dir,"studio-result.txt"),message); } catch(Exception) {}
            System.Environment.ExitCode=code;
            Application.Exit();
        }

        // The last "Error: ..." line the game wrote, with a space in front; "" if none.
        string LastError()
        {
            try
            {
                // The game's output is read to its end first.
                if (game != null) game.WaitForExit();
                string found = "";
                using (FileStream f = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(f))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                        if (line.StartsWith("Error: ", StringComparison.Ordinal)) found = line.Substring(7);
                }
                return found.Length > 0 ? "\n\n" + found + "\n\n" : "";
            }
            catch (Exception) { return ""; }
        }

        // ---- while the title runs (every 40 ms) ----

        void Watch()
        {
            if (game == null) return;
            if (game.HasExited)
            {
                int code = 0;
                try { code = game.ExitCode; } catch (InvalidOperationException) { }
                if (quitting) { if (trace != null) { trace.Finish(game, "user quit"); trace = null; } if(scene!=null) scene.Flush(); Application.Exit(); return; }
                BackToLauncher(window == IntPtr.Zero
                    ? "The title ended before its window appeared (code " + code + ")." + LastError() + " The rest is at the end of the newest log (Logs)."
                    : "The title ended (code " + code + "). Log: " + Path.GetFileName(logPath));
                return;
            }
            if (trace != null) trace.Tick(game);
            if (scene != null && trace != null) scene.SetMemory(trace.MemorySummary);
            if (window == IntPtr.Zero)
            {
                game.Refresh();
                IntPtr h = game.MainWindowHandle;
                if (h == IntPtr.Zero) return;
                window = h;
                if (loading != null) { loading.Close(); loading = null; }
            }
        }

        // A key the game's window was given (its line "victory-key F1" on standard output).
        void GameKey(string key)
        {
            if (game == null) return;
            if (key == "F1")
            {
                if (menu != null && menu.Visible) CloseMenu();
                else OpenMenu();
            }
            // F2 (diagnostics build): the frame being drawn is saved.
            else if (key == "F2" && Settings.Diag(store))
            {
                try
                {
                    Directory.CreateDirectory(Settings.CaptureDir);
                    File.WriteAllText(Path.Combine(Settings.CaptureDir, "go"), "go");
                    File.AppendAllText(Path.Combine(Settings.CaptureDir, "notes.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " F2, log " + Path.GetFileName(logPath) + "\r\n");
                }
                catch (IOException) { }
            }
        }

        void SetPriority()
        {
            if (game == null) return;
            try
            {
                string p = store.Get("priority", "normal");
                game.PriorityClass = p == "high" ? ProcessPriorityClass.High : p == "above" ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal;
            }
            catch (Exception) { }
        }

        void OpenMenu()
        {
            if (menu == null)
            {
                menu = new MenuForm(store, card, scene);
                menu.Back += CloseMenu;
                menu.Changed += delegate(Opt o)
                {
                    if (o.Key == "priority") SetPriority();
                };
                menu.Restart += delegate { RestartGame(); };
                menu.Quit += delegate { quitting = true; EndGame(); };
            }
            menu.Refill();
            PlaceMenu();
            menu.Show();
            menu.Activate();
        }

        void PlaceMenu()
        {
            Rectangle m = window != IntPtr.Zero ? Screen.FromHandle(window).Bounds : Screen.PrimaryScreen.Bounds;
            menu.Location = new Point(m.Left + (m.Width - menu.Width) / 2, m.Top + (m.Height - menu.Height) / 2);
        }

        void CloseMenu()
        {
            if (menu != null) menu.Hide();
            if (window != IntPtr.Zero) Native.SetForegroundWindow(window);
        }

        // Asks the window to close, then ends the process (the title has no way out of its own).
        void EndGame()
        {
            if (menu != null) menu.Hide();
            Process p = game;
            if (p == null) return;
            if (trace != null) trace.Mark("user requested stop/restart");
            try
            {
                if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(2500)) EndProcess(p); p.WaitForExit(5000); }
            }
            catch (Exception) { }
        }

        void RestartGame()
        {
            EndGame();
            BackToLauncher("");
            Play();
        }
    }


    // Original vector artwork, no third-party game assets.
    static class PadStatus
    {
        [StructLayout(LayoutKind.Sequential)] struct State {
            public uint Packet; public ushort Buttons; public byte LT, RT; public short LX,LY,RX,RY;
        }
        [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index,out State state);
        public static void Read(Label title,Label details) {
            try {
                for(uint i=0;i<4;i++) {
                    State s;
                    if(XInputGetState(i,out s)!=0)continue;
                    title.Text="Manette XInput "+(i+1)+" connectee";title.ForeColor=Theme.Good;
                    details.Text="Stick gauche : "+s.LX+" / "+s.LY+"\nStick droit : "+s.RX+" / "+s.RY+"\nGachettes : "+s.LT+" / "+s.RT+"  |  Boutons : 0x"+s.Buttons.ToString("X4");
                    return;
                }
                title.Text="Aucune manette XInput detectee";title.ForeColor=Theme.Dim;details.Text="Connecte une manette Xbox ou utilise le test Windows.";
            }catch(Exception){title.Text="Test XInput indisponible";details.Text="Utilise le test Windows.";}
        }
    }

    class ViceBanner : Panel
    {
        Image artwork;
        public ViceBanner() { DoubleBuffered = true; }
        public bool SetImage(string path)
        {
            if(string.IsNullOrEmpty(path)) { if(artwork!=null) artwork.Dispose(); artwork=null; Invalidate(); return true; }
            try {
                using(var stream=File.OpenRead(path)) using(var original=Image.FromStream(stream)) {
                    if(original.Width>8192 || original.Height>8192) return false;
                    var copy=new Bitmap(original);
                    if(artwork!=null) artwork.Dispose(); artwork=copy;
                }
                Invalidate(); return true;
            } catch(Exception) { return false; }
        }
        protected override void Dispose(bool disposing) { if(disposing && artwork!=null) artwork.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            if (Width < 1 || Height < 1) return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.ScaleTransform(Width / 806f, Height / 266f);
            using(var sky=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,0,806,266),Color.FromArgb(24,22,58),Color.FromArgb(240,118,136),78f))g.FillRectangle(sky,0,0,806,266);
            using(var sun=new SolidBrush(Color.FromArgb(255,201,146)))g.FillEllipse(sun,550,22,148,148);
            using(var sea=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,177,806,89),Color.FromArgb(127,63,103),Color.FromArgb(28,30,61),90f))g.FillRectangle(sea,0,177,806,89);
            using(var water=new Pen(Color.FromArgb(85,255,194,163),1f)){
                for(int i=0;i<9;i++){float y=180+i*9;g.DrawLine(water,470-i*17,y,755+i*4,y);}
            }
            int[] heights={30,59,45,79,63,36,95,51,70,43,82,28,57,38,64};
            using(var buildings=new SolidBrush(Color.FromArgb(64,36,75)))using(var windows=new SolidBrush(Color.FromArgb(100,246,170,143))){
                for(int i=0;i<heights.Length;i++){int x=360+i*29,h=heights[i];g.FillRectangle(buildings,x,177-h,22,h);for(int wy=184-h;wy<170;wy+=12){g.FillRectangle(windows,x+5,wy,3,4);g.FillRectangle(windows,x+13,wy,3,4);}}
            }
            using(var foreground=new SolidBrush(Color.FromArgb(23,21,39)))g.FillPolygon(foreground,new Point[]{new Point(0,232),new Point(300,225),new Point(525,244),new Point(806,219),new Point(806,266),new Point(0,266)});
            Palm(g,752,250,697,68,1.25f);Palm(g,794,250,780,116,.85f);Palm(g,385,244,406,135,.62f);
            if(artwork!=null){
                float scale=Math.Max(806f/artwork.Width,266f/artwork.Height);
                float iw=artwork.Width*scale,ih=artwork.Height*scale;
                g.DrawImage(artwork,(806-iw)/2,(266-ih)/2,iw,ih);
            }
            using(var shade=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,0,806,266),Color.FromArgb(248,17,14,30),Color.FromArgb(8,17,14,30),0f))g.FillRectangle(shade,0,0,806,266);
            using(var white=new SolidBrush(Color.White))using(var pink=new SolidBrush(Color.FromArgb(255,155,201)))using(var f=new Font("Segoe UI",39,FontStyle.Bold,GraphicsUnit.Pixel))using(var small=new Font("Segoe UI",12,FontStyle.Regular,GraphicsUnit.Pixel))using(var sub=new Font("Segoe UI",16,FontStyle.Regular,GraphicsUnit.Pixel)){
                g.DrawString("V I C E   C I T Y   E D I T I O N",small,pink,29,30);
                g.DrawString("VI ADAPTIVE",f,white,25,66);
                g.DrawString("PERFORMANCE ENGINE",sub,white,29,124);
                g.DrawString("Shaders  /  Streaming  /  Live diagnostics",small,white,29,166);
                g.DrawString("LOCAL ENGINE    |    v0.9 PREVIEW",small,pink,29,230);
            }
        }
        static void Palm(Graphics g,float bx,float by,float tx,float ty,float scale){
            using(var palm=new SolidBrush(Color.FromArgb(23,21,39)))using(var trunk=new Pen(palm,7*scale)){
                g.DrawBezier(trunk,bx,by,bx-16*scale,by-65*scale,tx+18*scale,ty+45*scale,tx,ty);
                for(int i=0;i<8;i++){double a=(i*35-170)*Math.PI/180;float x=tx+(float)Math.Cos(a)*53*scale,y=ty+(float)Math.Sin(a)*41*scale;g.FillPolygon(palm,new PointF[]{new PointF(tx,ty),new PointF((tx+x)/2,(ty+y)/2-12*scale),new PointF(x,y),new PointF((tx+x)/2+4*scale,(ty+y)/2+4*scale)});}
            }
        }
    }

    // Sample at most once per 2 seconds; flush each sample so a hard reset leaves useful history.
    // No frame captures, memory dumps, uploads, credentials or automatic killing of the game.
    sealed class SessionTrace
    {
        [StructLayout(LayoutKind.Sequential)]
        class Memory
        {
            public uint Length=64, Load;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In,Out] Memory m);
        readonly string file, events, gpuFile;
        volatile bool stopGpu;
        Thread gpuWorker;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long lastMs=-2000;
        double lastCpu=-1;
        double peakCommit, lowRam=double.MaxValue, peakPrivate;
        int samples, pressureSamples;
        bool finished;
        const double MiB=1048576.0;
        static string N(double n) { return n.ToString("0.0", CultureInfo.InvariantCulture); }
        public string MemorySummary { get; private set; }

        public SessionTrace(string logPath, Process p, string gpu, double vram, string exe, string engine)
        {
            file=Path.ChangeExtension(logPath,"telemetry.csv");
            events=Path.ChangeExtension(logPath,"session.txt");
            gpuFile=Path.ChangeExtension(logPath,"gpu.csv");
            File.WriteAllText(file,"utc,elapsed_ms,ram_free_mib,ram_total_mib,commit_used_mib,commit_limit_mib,commit_pct,process_working_mib,process_private_mib,process_cpu_pct,threads,handles,pressure\n");
            Mark("START pid="+p.Id+" gpu="+gpu+" dedicated_vram_gib="+N(vram)+" logical_cpu="+Environment.ProcessorCount+" os="+Environment.OSVersion.Version+" engine_version="+FileVersionInfo.GetVersionInfo(engine).FileVersion);
            Mark("Build bytes="+new FileInfo(exe).Length+" engine bytes="+new FileInfo(engine).Length+" engine modified UTC="+File.GetLastWriteTimeUtc(engine).ToString("o"));
            try { Mark("Game drive free MiB="+N(new DriveInfo(Path.GetPathRoot(exe)).AvailableFreeSpace/MiB)); } catch (Exception) {}
            Tick(p);
            StartGpu(gpu);
        }
        void StartGpu(string gpu)
        {
            if(string.IsNullOrEmpty(gpu) || gpu.IndexOf("NVIDIA",StringComparison.OrdinalIgnoreCase)<0) return;
            string smi=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"nvidia-smi.exe");
            if(!File.Exists(smi)) smi=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVIDIA Corporation\NVSMI\nvidia-smi.exe");
            if(!File.Exists(smi)) { Mark("NVIDIA telemetry unavailable (nvidia-smi not found in standard paths)."); return; }
            gpuWorker=new Thread(delegate() {
                try {
                    File.WriteAllText(gpuFile,"utc,index,driver_version,gpu_util_pct,memory_used_mib,memory_total_mib,temperature_c\n");
                    while(!stopGpu) {
                        using(var proc=new Process()) {
                            proc.StartInfo=new ProcessStartInfo(smi,"--query-gpu=index,driver_version,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits");
                            proc.StartInfo.UseShellExecute=false; proc.StartInfo.CreateNoWindow=true; proc.StartInfo.RedirectStandardOutput=true;
                            proc.Start();
                            if(proc.WaitForExit(2000)) {
                                string result=proc.StandardOutput.ReadToEnd();
                                if(proc.ExitCode==0 && !stopGpu) foreach(string row in result.Split(new char[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) File.AppendAllText(gpuFile,DateTime.UtcNow.ToString("o")+","+row+"\n");
                            } else { try { proc.Kill(); } catch(Exception) {} }
                        }
                        for(int i=0;i<50 && !stopGpu;i++) Thread.Sleep(100);
                    }
                } catch(Exception e) { Mark("GPU telemetry unavailable: "+e.GetType().Name); }
            });
            gpuWorker.IsBackground=true; gpuWorker.Start();
        }
        public void Mark(string message)
        {
            try { File.AppendAllText(events,DateTime.UtcNow.ToString("o")+" "+message.Replace("\r"," ").Replace("\n"," ")+"\n"); } catch (Exception) {}
        }
        public void Tick(Process p)
        {
            if (finished || p==null) return;
            long now=clock.ElapsedMilliseconds, delta=now-lastMs;
            if (delta<2000) return;
            lastMs=now;
            try
            {
                Memory m=new Memory();
                if(!GlobalMemoryStatusEx(m)) return;
                p.Refresh();
                double cpu=p.TotalProcessorTime.TotalMilliseconds;
                string cpuPct=lastCpu<0?"":N(Math.Max(0,Math.Min(100,(cpu-lastCpu)/delta/Environment.ProcessorCount*100)));
                lastCpu=cpu;
                double used=(m.TotalPageFile-m.AvailPageFile)/MiB, cap=m.TotalPageFile/MiB;
                double pct=cap>0?used/cap*100:0, free=m.AvailPhys/MiB, priv=p.PrivateMemorySize64/MiB;
                string pressure=pct>=95 || free<1024?"critical":pct>=85 || free<3072?"high":"normal";
                peakCommit=Math.Max(peakCommit,pct); lowRam=Math.Min(lowRam,free); peakPrivate=Math.Max(peakPrivate,priv);
                samples++; if(pressure!="normal") pressureSamples++;
                MemorySummary="RAM libre "+N(free/1024)+" GiB | Commit "+N(pct)+"% | CPU "+cpuPct+"% | "+pressure;
                string line=string.Join(",",new string[]{DateTime.UtcNow.ToString("o"),now.ToString(CultureInfo.InvariantCulture),N(free),N(m.TotalPhys/MiB),N(used),N(cap),N(pct),N(p.WorkingSet64/MiB),N(priv),cpuPct,p.Threads.Count.ToString(CultureInfo.InvariantCulture),p.HandleCount.ToString(CultureInfo.InvariantCulture),pressure});
                File.AppendAllText(file,line+"\n");
                if (pressure=="critical" && pressureSamples%5==1) Mark("CRITICAL memory pressure; reduce background load before next session.");
            }
            catch (Exception e) { Mark("Sample unavailable: "+e.GetType().Name); }
        }
        public void Finish(Process p,string reason)
        {
            if(finished) return; finished=true; stopGpu=true;
            string code="unknown";
            try { if(p!=null && p.HasExited) { p.WaitForExit(); code=p.ExitCode+" (0x"+unchecked((uint)p.ExitCode).ToString("X8")+")"; } } catch(Exception) {}
            Mark("END elapsed_ms="+clock.ElapsedMilliseconds+" exit="+code+" reason="+reason);
            Mark("SUMMARY samples="+samples+" pressure_samples="+pressureSamples+" peak_commit_pct="+N(peakCommit)+" lowest_ram_free_mib="+(samples>0?N(lowRam):"unknown")+" peak_private_mib="+N(peakPrivate));
            if(samples>0 && (peakCommit>=85 || lowRam<3072)) Mark("NEXT RUN: keep system-managed pagefile; close other applications; test Series S/1080p with Frame Generation off; compare logs.");
        }
        public static void LauncherFault(object error)
        {
            try { Directory.CreateDirectory(Store.LogDir); File.AppendAllText(Path.Combine(Store.LogDir,"launcher-errors.log"),DateTime.UtcNow.ToString("o")+" "+Convert.ToString(error)+"\n"); } catch(Exception) {}
        }
    }


    // Manually labelled areas. Metrics are observations, not game coordinates.
    // Persistent summaries retain only numeric statistics and a fixed area name.
    sealed class LiveSceneMetrics
    {
        public static readonly string[] Areas={"Non classe","Ville dense","Route / autoroute","Campagne","Plage / eau","Interieur","Cinématique"};
        static readonly Regex Frame=new Regex(@"frame times: (\d+) frames, median ([\d.]+) ms, p95 ([\d.]+), p99 ([\d.]+), longest ([\d.]+); (\d+) over 50 ms, (\d+) over 100 ms",RegexOptions.CultureInvariant);
        static readonly Regex Metric=new Regex(@"adaptive metrics: fps=([\d.]+) cpu_ms=([\d.]+) gpu_wait_ms=([\d.]+) copy_ms=([\d.]+) texture_ms=([\d.]+) draws=(\d+) queued=(\d+) vram_used_mib=(\d+) vram_budget_mib=(\d+) pressure=([01])",RegexOptions.CultureInvariant);
        sealed class Stat { public long Count,Frames,Over50,Over100; public double FpsSum,P95Sum,Worst; }
        readonly object gate=new object();
        readonly string file, history;
        readonly Dictionary<string,Stat> stats=new Dictionary<string,Stat>();
        string area=Areas[0], memory="", fault="", latest="", pipeline="";
        double p95,p99,worst;
        long frames,over50,over100;
        bool hasFrame;
        DateTime frameAt,updated;
        int sinceSave;
        public LiveSceneMetrics(string logPath)
        {
            file=Path.ChangeExtension(logPath,"zones.csv");
            history=Path.Combine(Store.Dir,"zone-history-v1.tsv");
            foreach(string a in Areas) stats[a]=new Stat();
            try {
                File.WriteAllText(file,"utc,area,fps,cpu_ms,gpu_wait_ms,copy_ms,texture_ms,draws,queued,vram_used_mib,vram_budget_mib,pressure,p95_ms,p99_ms,worst_ms,over50,over100,marker\n");
                if(File.Exists(history)) foreach(string line in File.ReadAllLines(history)) {
                    string[] v=line.Split('\t');
                    if(v.Length!=8 || !stats.ContainsKey(v[0])) continue;
                    Stat st=stats[v[0]];
                    long.TryParse(v[1],out st.Count); long.TryParse(v[2],out st.Frames);
                    long.TryParse(v[3],out st.Over50); long.TryParse(v[4],out st.Over100);
                    double.TryParse(v[5],NumberStyles.Float,CultureInfo.InvariantCulture,out st.FpsSum);
                    double.TryParse(v[6],NumberStyles.Float,CultureInfo.InvariantCulture,out st.P95Sum);
                    double.TryParse(v[7],NumberStyles.Float,CultureInfo.InvariantCulture,out st.Worst);
                }
            } catch(Exception) {}
        }
        static double Num(string s) { double n; return double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out n)?n:0; }
        static string N(double n) { return n.ToString("0.0",CultureInfo.InvariantCulture); }
        public string Area { get { lock(gate) return area; } }
        public void SetMemory(string value) { lock(gate) memory=value??""; }
        void Append(string row) { try { File.AppendAllText(file,row+"\n"); } catch(Exception) {} }
        public void SelectArea(string value) { lock(gate) { if(!stats.ContainsKey(value)) return; area=value; hasFrame=false; Append(DateTime.UtcNow.ToString("o")+","+area+new string(',',16)+"zone_changed"); } }
        public void MarkIssue() { lock(gate) { Append(DateTime.UtcNow.ToString("o")+","+area+new string(',',16)+"user_visual_or_stutter_issue"); fault="Defaut signale a "+DateTime.Now.ToString("HH:mm:ss"); } }
        void Save()
        {
            try {
                var lines=new List<string>();
                foreach(var kv in stats) {
                    var t=kv.Value;
                    lines.Add(string.Join("\t",new string[]{kv.Key,t.Count.ToString(CultureInfo.InvariantCulture),t.Frames.ToString(CultureInfo.InvariantCulture),t.Over50.ToString(CultureInfo.InvariantCulture),t.Over100.ToString(CultureInfo.InvariantCulture),t.FpsSum.ToString("R",CultureInfo.InvariantCulture),t.P95Sum.ToString("R",CultureInfo.InvariantCulture),t.Worst.ToString("R",CultureInfo.InvariantCulture)}));
                }
                string tmp=history+".tmp";
                File.WriteAllLines(tmp,lines.ToArray());
                if(File.Exists(history)) File.Replace(tmp,history,null); else File.Move(tmp,history);
            } catch(Exception) {}
        }
        public void Flush() { lock(gate) Save(); }
        public void Observe(string line)
        {
            if(line.IndexOf("adaptive pipeline:",StringComparison.Ordinal)>=0) {
                Match p=Regex.Match(line,@"adaptive pipeline: pending=(\d+) wait_total_us=(\d+) wait_max_us=(\d+) waits=(\d+) timeouts=(\d+)");
                if(p.Success) lock(gate) pipeline="Pipelines "+p.Groups[1].Value+" | Attente max "+N(Num(p.Groups[3].Value)/1000)+" ms | Timeouts "+p.Groups[5].Value;
                return;
            }
            if(line.IndexOf("frame times:",StringComparison.Ordinal)<0 && line.IndexOf("adaptive metrics:",StringComparison.Ordinal)<0) {
                if(line.IndexOf("host memory pressure:",StringComparison.Ordinal)>=0 || line.IndexOf("host GPU failure",StringComparison.Ordinal)>=0 || line.IndexOf("shader does not translate",StringComparison.Ordinal)>=0) lock(gate) fault="Alerte moteur: "+(line.IndexOf("host GPU failure",StringComparison.Ordinal)>=0?"GPU":line.IndexOf("shader does not translate",StringComparison.Ordinal)>=0?"shader non traduit":"pression memoire");
                return;
            }
            lock(gate) {
                Match f=Frame.Match(line);
                if(f.Success) {
                    frames=(long)Num(f.Groups[1].Value); p95=Num(f.Groups[3].Value); p99=Num(f.Groups[4].Value); worst=Num(f.Groups[5].Value);
                    over50=(long)Num(f.Groups[6].Value); over100=(long)Num(f.Groups[7].Value);
                    frameAt=DateTime.UtcNow; hasFrame=true; return;
                }
                Match m=Metric.Match(line);
                if(!m.Success) return;
                updated=DateTime.UtcNow;
                string[] values=new string[10];
                for(int i=0;i<10;i++) values[i]=m.Groups[i+1].Value;
                latest="FPS rendus "+values[0]+" | CPU soumission "+values[1]+" ms | Attente GPU "+values[2]+" ms\nVRAM "+values[7]+"/"+values[8]+" MiB | Textures en file "+values[6]+" | Draws "+values[5];
                if(!hasFrame || (updated-frameAt).TotalSeconds>3) return;
                hasFrame=false;
                Stat t=stats[area];
                t.Count++; t.Frames+=frames; t.Over50+=over50; t.Over100+=over100;
                t.FpsSum+=Num(values[0]); t.P95Sum+=p95; t.Worst=Math.Max(t.Worst,worst);
                Append(updated.ToString("o")+","+area+","+string.Join(",",values)+","+N(p95)+","+N(p99)+","+N(worst)+","+over50+","+over100+",");
                if(++sinceSave>=15) { sinceSave=0; Save(); }
            }
        }
        public string Display()
        {
            lock(gate) {
                string v=latest.Length==0?"En attente des mesures du moteur":latest;
                if(latest.Length>0 && (DateTime.UtcNow-updated).TotalSeconds>5) v="Mesures anciennes / moteur sans nouvelles donnees\n"+v;
                else if(latest.Length>0) v+="\nP95 "+N(p95)+" ms | P99 "+N(p99)+" ms | Stalls >100 ms "+over100;
                return v+"\n"+memory+"\n"+pipeline+"\n"+fault;
            }
        }
        public string AreaSummary()
        {
            lock(gate) {
                Stat t=stats[area];
                if(t.Count==0) return area+": pas encore de mesures.";
                return area+"\n"+t.Count+" fenetres de mesure, "+t.Frames+" images\nFPS moyen des fenetres: "+N(t.FpsSum/t.Count)+"\nMoyenne des p95: "+N(t.P95Sum/t.Count)+" ms\nPire image: "+N(t.Worst)+" ms\nImages >50 ms: "+t.Over50+" | >100 ms: "+t.Over100+"\n\nHistorique local, toutes configurations confondues. Ne constitue pas un benchmark A/B.";
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (Mutex one = new Mutex(true, "FoxhoundLauncher-7c1e", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Foxhound is running already (press F1 in the game for its settings).", "Foxhound", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { SessionTrace.LauncherFault(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { SessionTrace.LauncherFault(e.ExceptionObject); };
                Application.Run(new MainForm(args));
            }
        }
    }
}
