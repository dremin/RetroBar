using System.Windows;
using System.Windows.Controls;

namespace RetroBar.Controls.Superbar
{
    internal partial class SuperbarOptions : UserControl
    {
        internal SuperbarOptions()
        {
            InitializeComponent();
        }

        private void ManagePins_Click(object sender, RoutedEventArgs e)
        {
            SuperbarPinEditor.Open(Window.GetWindow(this));
        }
    }
}
