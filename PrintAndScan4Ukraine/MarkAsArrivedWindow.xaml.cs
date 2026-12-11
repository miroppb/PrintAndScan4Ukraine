using PrintAndScan4Ukraine.ViewModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for MarkAsArrivedWindow.xaml
	/// </summary>
	public partial class MarkAsArrivedWindow : Window
	{
		private readonly PackagesViewModel _viewModel;

		public MarkAsArrivedWindow(PackagesViewModel viewModel)
		{
			InitializeComponent();
			_viewModel = viewModel;
			DataContext = _viewModel;
			PreviewKeyDown += _viewModel.PreviewKeyDownEvent;
			_viewModel.ClosingRequest += (sender, e) => Close();
			Closed += (_, _) => _viewModel.CancelLifetime();

            if (DataContext is INotifyPropertyChanged npc)
            {
                npc.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "CodesScanned")
                    {
                        Dispatcher.Invoke(() =>
                        {
                            var sb = (Storyboard)FindResource("FlashAnimation");
                            sb.Begin();
                        });
                    }
                };
            }

        }
    }
}
