// Entry point: the window, or the command line when the first argument is a command.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;

[assembly: AssemblyTitle("Canoe <-> snes9x")]
[assembly: AssemblyProduct("CanoeSnes9x")]
[assembly: AssemblyVersion("1.2.1.0")]
[assembly: AssemblyFileVersion("1.2.1.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.5")]

namespace StateConv
{
    public static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        [STAThread]
        public static int Main(string[] a)
        {
            bool dev = false;
#if DEV
            dev = a.Length > 0 && a[0] == "dev";
#endif
            if (a.Length == 0 || a[0] != "convert" && !dev && a[0] != "--help" && a[0] != "/?") { MainForm.Start(a); return 0; }
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) AttachConsole(-1);
#if DEV
            if (dev) { var d = new string[a.Length - 1]; Array.Copy(a, 1, d, 0, d.Length); return Dev.Run(d); }
#endif
            if (a[0] != "convert" || a.Length < 2) { Console.WriteLine(T.Usage); return 2; }
            var j = new Job();
            try
            {
                for (int i = 1; i < a.Length; i++)
                    switch (a[i])
                    {
                        case "--rom": j.RomFile = a[++i]; break;
                        case "--out": j.OutDir = a[++i]; break;
                        case "--code": j.Code = a[++i]; break;
                        case "--into": j.Template = a[++i]; break;
                        case "--name": j.Name = a[++i]; break;
                        case "--format": j.Format = int.Parse(a[++i]); if (j.Format < 7 || j.Format > 12) throw new FormatException(); break;
                        case "--preset": j.Preset = Convert.ToInt32(a[++i], 16); break;
                        case "--rewind": j.Rewind = true; break;
                        case "--force": j.Force = true; break;
                        default: if (a[i].StartsWith("--")) throw new FormatException(); j.Inputs.Add(a[i]); break;
                    }
            }
            catch (Exception e) { if (e is FormatException || e is IndexOutOfRangeException || e is OverflowException) { Console.WriteLine(T.Usage); return 2; } throw; }
            j.Log = (k, s) => Console.WriteLine((k == Kind.Error ? T.PError : k == Kind.Warn ? T.PWarn : "") + s); j.Run(); return j.Errors > 0 ? 1 : 0;
        }
    }
}
