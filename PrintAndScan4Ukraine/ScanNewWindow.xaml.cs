using miroppb;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for ScanNewWindow.xaml
	/// </summary>
	public partial class ScanNewWindow : Window
	{
		private readonly PackagesViewModel _viewModel;

		public ScanNewWindow(PackagesViewModel vm)
		{
			InitializeComponent();
			_viewModel = vm;
			DataContext = _viewModel;
			PreviewKeyDown += ScanNewWindow_PreviewKeyDown;
			_viewModel.ClosingRequest += (sender, e) => Close();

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

		private async void ScanNewWindow_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			try
			{
				await _viewModel.NewPreviewKeyDownAsync(sender, e);
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in ScanNewWindow_PreviewKeyDown");
			}
		}
	}
}
