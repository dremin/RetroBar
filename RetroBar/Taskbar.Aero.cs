using RetroBar.Controls.Aero;
using RetroBar.Utilities;
using System.Windows.Controls;

namespace RetroBar
{
    public partial class Taskbar
    {
        private AeroGlass _glass;

        private void UpdateBackground()
        {
            _glass?.Dispose();
            _glass = null;
            if (Settings.Instance.UsesAero)
            {
                _glass = new AeroGlass(this, GlassSurface, (Dock)AppBarEdge, TaskArea);
                return;
            }
            SetBlur(AllowsBlur());
        }
    }
}
