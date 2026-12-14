using System.Windows.Controls;

namespace PrintAndScan4Ukraine.Controls
{
    /// <summary>
    /// Full-window progress overlay. It binds to the DataContext's
    /// SpinnerVisible/LoadingText, so any window using a PackagesViewModel
    /// can drop it in and block input while a user-initiated call runs.
    /// </summary>
    public partial class LoadingOverlay : UserControl
    {
        public LoadingOverlay()
        {
            InitializeComponent();
        }
    }
}
