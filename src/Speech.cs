// Speaking announcements. NVDA is used directly through its controller
// client (bundled inside the .exe), JAWS through its COM interface, and any
// other screen reader (Narrator and so on) through UI Automation
// notifications raised on a control in the main window.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Automation;

namespace FmDxAccessible
{
    static class Speech
    {
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibrary(string path);

        [DllImport("nvdaControllerClient.dll", CharSet = CharSet.Unicode)]
        static extern int nvdaController_speakText(string text);

        [DllImport("nvdaControllerClient.dll")]
        static extern int nvdaController_testIfRunning();

        [DllImport("nvdaControllerClient.dll")]
        static extern int nvdaController_cancelSpeech();

        [DllImport("nvdaControllerClient.dll", CharSet = CharSet.Unicode)]
        static extern int nvdaController_brailleMessage(string text);

        static bool nvdaLoaded, nvdaTried;
        static DateTime nvdaChecked = DateTime.MinValue;
        static bool nvdaRunning;
        static object jaws;
        static DateTime jawsChecked = DateTime.MinValue;

        public static Control NotificationTarget;  // a control in the main window, for UIA notifications
        public static bool Muted;                  // self-tests: write history only

        static bool LoadNvda()
        {
            if (nvdaTried) return nvdaLoaded;
            nvdaTried = true;
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FM-DX Accessible");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "nvdaControllerClient.dll");
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("native.nvdaControllerClient.dll"))
                {
                    if (s == null) return false;
                    if (!File.Exists(path) || new FileInfo(path).Length != s.Length)
                    {
                        using (var f = File.Create(path)) s.CopyTo(f);
                    }
                }
                nvdaLoaded = LoadLibrary(path) != IntPtr.Zero;
            }
            catch { nvdaLoaded = false; }
            return nvdaLoaded;
        }

        static bool NvdaRunning()
        {
            if (!LoadNvda()) return false;
            if ((DateTime.UtcNow - nvdaChecked).TotalSeconds > 3)
            {
                try { nvdaRunning = nvdaController_testIfRunning() == 0; } catch { nvdaRunning = false; }
                nvdaChecked = DateTime.UtcNow;
            }
            return nvdaRunning;
        }

        static object Jaws()
        {
            if ((DateTime.UtcNow - jawsChecked).TotalSeconds > 3)
            {
                jawsChecked = DateTime.UtcNow;
                try
                {
                    if (Process.GetProcessesByName("jfw").Length == 0) { jaws = null; }
                    else if (jaws == null)
                    {
                        var t = Type.GetTypeFromProgID("FreedomSci.JawsApi");
                        jaws = t != null ? Activator.CreateInstance(t) : null;
                    }
                }
                catch { jaws = null; }
            }
            return jaws;
        }

        public static string Engine()
        {
            if (NvdaRunning()) return "NVDA";
            if (Jaws() != null) return "JAWS";
            return "Windows screen reader notifications";
        }

        public static void Speak(string text)
        {
            if (Muted || string.IsNullOrWhiteSpace(text)) return;
            if (NvdaRunning())
            {
                try { if (nvdaController_speakText(text) == 0) return; } catch { }
                nvdaChecked = DateTime.MinValue;
            }
            var j = Jaws();
            if (j != null)
            {
                try { j.GetType().InvokeMember("SayString", BindingFlags.InvokeMethod, null, j, new object[] { text, false }); return; }
                catch { jaws = null; }
            }
            var c = NotificationTarget;
            if (c != null && !c.IsDisposed && c.IsHandleCreated)
            {
                try { c.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other, AutomationNotificationProcessing.All, text); }
                catch { }
            }
        }

        public static void Cancel()
        {
            if (NvdaRunning()) { try { nvdaController_cancelSpeech(); } catch { } }
        }
    }
}
