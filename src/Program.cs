// FM-DX Accessible for Windows: entry point. The NAudio libraries are
// stored inside the .exe and loaded from there, so the program is one file.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace FmDxAccessible
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name + ".dll";
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("lib." + name))
                {
                    if (st == null) return null;
                    var bytes = new byte[st.Length];
                    st.Read(bytes, 0, bytes.Length);
                    return Assembly.Load(bytes);
                }
            };
            if (args.Length > 0 && args[0] == "--selftest") return Tests.Run(args);
            return Run(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.Message, "FM-DX Accessible error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Web.UserAgent = MainForm.UserAgent;
            var options = StartOptions.Parse(args);
            Application.Run(new MainForm(options, Settings.Load()));
            return 0;
        }
    }
}
