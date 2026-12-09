using CodingSeb.Localization;
using miroppb;
using PrintAndScan4Ukraine.Data;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Model
{
    public partial class Package : INotifyPropertyChanged, INotifyDataErrorInfo
    {
        private readonly Dictionary<string, List<string>> _errors = [];

        public string OriginalPackageId { get; set; } = string.Empty; // Set this when editing starts

        // --- INotifyDataErrorInfo ---
        public bool HasErrors => _errors.Any();
        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

        public IEnumerable GetErrors(string? propertyName)
            => _errors.TryGetValue(propertyName!, out var errors) ? errors : Enumerable.Empty<string>();

        private void AddError(string propertyName, string error)
        {
            if (!_errors.ContainsKey(propertyName))
                _errors[propertyName] = new List<string>();
            if (!_errors[propertyName].Contains(error))
            {
                _errors[propertyName].Add(error);
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            }
        }

        private void ClearErrors(string propertyName)
        {
            if (_errors.Remove(propertyName))
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        }

        private static readonly Lazy<IPackageDataProvider> ValidationProvider =
            new(() => new APIPackageDataProvider(ApiService.Create()));

        private CancellationTokenSource? _idValidationCts;

        private async Task ValidateNewPackageIdAsync()
        {
            // Debounce: NewPackageId is raised on every keystroke. Cancel any
            // in-flight check so only the final value produces an error.
            _idValidationCts?.Cancel();
            var cts = new CancellationTokenSource();
            _idValidationCts = cts;

            try
            {
                await Task.Delay(300, cts.Token).ConfigureAwait(true);

                ClearErrors(nameof(NewPackageId));

                string id = (NewPackageId ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(id))
                {
                    AddError(nameof(NewPackageId), "Package ID cannot be empty.");
                    return;
                }

                if (string.Equals(id, OriginalPackageId.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
                    return;

                if (!APIPackageDataProvider.IsValidPackageId(id))
                {
                    AddError(nameof(NewPackageId), Loc.Tr("PAS4U.MainWindow.WrongPackageIdFormat", "Package ID must look like CV123456789US."));
                    return;
                }

                bool exists = await ValidationProvider.Value.VerifyIfExists(id, cts.Token).ConfigureAwait(true);
                if (cts.IsCancellationRequested)
                    return;

                if (exists)
                    AddError(nameof(NewPackageId), "ID already exists.");
            }
            catch (OperationCanceledException)
            {
                // A newer keystroke superseded this validation.
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception validating new package ID");
            }
        }

        private void ValidatePhone(string property, string? value)
        {
            ClearErrors(property);

            if (!string.IsNullOrEmpty(value) && value.Length > 15)
            {
                AddError(property, Loc.Tr("PAS4U.MainWindow.PhoneNumberLessThan15Digits", "Phone number has to be less than 15 digits"));
            }

            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(property));

            RaisePropertyChanged(nameof(PhoneNumbersValid));
            RaisePropertyChanged(nameof(HasErrors));
        }
    }
}
