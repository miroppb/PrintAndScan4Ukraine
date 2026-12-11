namespace PrintAndScan4Ukraine.Services
{
    public enum DialogIcon
    {
        None,
        Information,
        Warning,
        Error,
        Question
    }

    /// <summary>
    /// User-facing dialogs, kept behind an interface so data providers and view
    /// models stay free of WPF/MessageBox dependencies and remain testable.
    /// </summary>
    public interface IDialogService
    {
        void ShowMessage(string message, string? title = null, DialogIcon icon = DialogIcon.Information);

        void ShowError(string message, string? title = null);

        /// <summary>Yes/No question. Returns true for Yes.</summary>
        bool Confirm(string message, string? title = null, DialogIcon icon = DialogIcon.Question);

        /// <summary>OK/Cancel question. Returns true for OK.</summary>
        bool AskOkCancel(string message, string? title = null, DialogIcon icon = DialogIcon.Warning);

        /// <summary>Text prompt. Returns null when cancelled.</summary>
        string? Prompt(string message, string? title = null, string? defaultValue = null);
    }

    /// <summary>No-op implementation used as a safe default in tests and models.</summary>
    public sealed class NullDialogService : IDialogService
    {
        public static NullDialogService Instance { get; } = new();

        private NullDialogService()
        {
        }

        public void ShowMessage(string message, string? title = null, DialogIcon icon = DialogIcon.Information) { }

        public void ShowError(string message, string? title = null) { }

        public bool Confirm(string message, string? title = null, DialogIcon icon = DialogIcon.Question) => false;

        public bool AskOkCancel(string message, string? title = null, DialogIcon icon = DialogIcon.Warning) => false;

        public string? Prompt(string message, string? title = null, string? defaultValue = null) => defaultValue;
    }
}
