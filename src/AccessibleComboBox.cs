// A drop-down list that tells screen readers when its choice changes.
//
// In .NET Framework 4.8, WinForms gives combo boxes their own UI Automation
// support, so NVDA talks to them through UI Automation. But when the selection
// changes with Up or Down while the box is closed, WinForms raises no UI
// Automation event, so NVDA stays silent until asked (NVDA+Tab). This raises
// the "value changed" event that NVDA listens for, so each choice is read as
// you arrow through, as in a plain Windows combo box.
using System;
using System.Reflection;
using System.Windows.Forms;

namespace FmDxAccessible
{
    class AccessibleComboBox : ComboBox
    {
        const int UIA_ValueValuePropertyId = 30045;
        static readonly MethodInfo raise = typeof(AccessibleObject).GetMethod("RaiseAutomationPropertyChangedEvent",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(int), typeof(object), typeof(object) }, null);

        string lastText = "";

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            var now = SelectedIndex >= 0 ? GetItemText(SelectedItem) : "";
            var before = lastText;
            lastText = now;
            // Only for changes the user makes on the closed box: an open list
            // already announces each item, and the program's own updates
            // happen while the box doesn't have focus.
            if (!Focused || DroppedDown || !IsHandleCreated || now == before) return;
            try { raise?.Invoke(AccessibilityObject, new object[] { UIA_ValueValuePropertyId, before, now }); }
            catch { /* announcing is a nicety; never let it break the box */ }
        }
    }
}
