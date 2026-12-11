using System;
using System.Threading;

namespace PrintAndScan4Ukraine.ViewModel
{
	public abstract class ClosableViewModel : ObservableObject
	{
		private readonly CancellationTokenSource _lifetime = new();

		public event EventHandler? ClosingRequest;

		/// <summary>
		/// Cancelled when the owning window closes. Long-running operations
		/// should pass this token to the data provider so they stop when the
		/// window goes away.
		/// </summary>
		public CancellationToken LifetimeToken => _lifetime.Token;

		/// <summary>Call from the window's Closed/Closing handler.</summary>
		public void CancelLifetime()
		{
			try
			{
				_lifetime.Cancel();
			}
			catch (ObjectDisposedException)
			{
			}
		}

		protected void OnClosingRequest()
		{
			ClosingRequest?.Invoke(this, EventArgs.Empty);
		}
	}
}
