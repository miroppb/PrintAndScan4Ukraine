namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// File pickers used by view models. Keeping them behind an interface
    /// avoids a direct dependency on WPF dialogs and keeps the view models
    /// unit-testable.
    /// </summary>
    public interface IFileService
    {
        /// <summary>Returns the chosen path, or null when the user cancels.</summary>
        string? PickSaveFile(string filter = "Excel File|*.xlsx", string defaultExt = ".xlsx");

        /// <summary>Returns the chosen path, or null when the user cancels.</summary>
        string? PickOpenFile(string filter = "All files|*.*");
    }

    public sealed class WpfFileService : IFileService
    {
        public string? PickSaveFile(string filter = "Excel File|*.xlsx", string defaultExt = ".xlsx")
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = filter,
                DefaultExt = defaultExt
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? PickOpenFile(string filter = "All files|*.*")
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }
}
