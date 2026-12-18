using PrintAndScan4Ukraine.Services;
using System.Collections.Generic;

namespace PrintAndScan4UkraineTests.Fakes
{
    /// <summary>Records dialogs instead of showing them.</summary>
    public sealed class FakeDialogService : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Errors { get; } = new();
        public List<string> Confirmations { get; } = new();

        public bool ConfirmResult { get; set; } = true;
        public bool OkCancelResult { get; set; } = true;
        public string? PromptResult { get; set; }

        public void ShowMessage(string message, string? title = null, DialogIcon icon = DialogIcon.Information)
            => Messages.Add(message);

        public void ShowError(string message, string? title = null)
            => Errors.Add(message);

        public bool Confirm(string message, string? title = null, DialogIcon icon = DialogIcon.Question)
        {
            Confirmations.Add(message);
            return ConfirmResult;
        }

        public bool AskOkCancel(string message, string? title = null, DialogIcon icon = DialogIcon.Warning)
        {
            Confirmations.Add(message);
            return OkCancelResult;
        }

        public string? Prompt(string message, string? title = null, string? defaultValue = null)
        {
            Messages.Add(message);
            return PromptResult ?? defaultValue;
        }
    }
}
