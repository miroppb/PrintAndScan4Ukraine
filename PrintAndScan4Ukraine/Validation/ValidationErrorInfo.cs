using CodingSeb.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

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

        /// <summary>
        /// Adds a validation error for a property. Used by view models and
        /// validators so <see cref="Package"/> itself stays free of network
        /// access and UI concerns.
        /// </summary>
        public void SetError(string propertyName, string error)
        {
            if (!_errors.TryGetValue(propertyName, out var list))
            {
                list = new List<string>();
                _errors[propertyName] = list;
            }

            if (list.Contains(error))
                return;

            list.Add(error);
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        }

        /// <summary>Clears all validation errors for a property.</summary>
        public void ClearError(string propertyName)
        {
            if (_errors.Remove(propertyName))
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        }

        private void ClearErrors(string propertyName) => ClearError(propertyName);

        private void ValidatePhone(string property, string? value)
        {
            ClearErrors(property);

            if (!string.IsNullOrEmpty(value) && value.Length > 15)
            {
                SetError(property, Loc.Tr("PAS4U.MainWindow.PhoneNumberLessThan15Digits", "Phone number has to be less than 15 digits"));
            }

            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(property));

            RaisePropertyChanged(nameof(PhoneNumbersValid));
            RaisePropertyChanged(nameof(HasErrors));
        }
    }
}
