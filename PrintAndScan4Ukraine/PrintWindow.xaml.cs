using miroppb;
using Newtonsoft.Json;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for PrintWindow.xaml
	/// </summary>
	public partial class PrintWindow : Window
	{
		private readonly PrintViewModel _viewmodel;

		public PrintWindow(PrintViewModel viewModel)
		{
			InitializeComponent();
			Libmiroppb.Log("Welcome to (Print) And Scan 4 Ukraine. v" + Assembly.GetEntryAssembly()!.GetName().Version);
			_viewmodel = viewModel;
			DataContext = _viewmodel;
			this.Loaded += Window_Loaded;
			Closed += (_, _) => _viewmodel.CancelLifetime();
        }

		private void Window_Loaded(object sender, RoutedEventArgs e)
		{
			try
			{
				_viewmodel.Printers.Clear();
				_viewmodel.LoadPrinters();
				Libmiroppb.Log($"Getting List of Printers: {JsonConvert.SerializeObject(_viewmodel.Printers)}");
				if (_viewmodel.Printers.Count > 0)
					_viewmodel.SelectedPrinter = _viewmodel.Printers.Where(x => x.Contains("ZPL")).FirstOrDefault()!;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in Window_Loaded");
			}
		}
    }
}
