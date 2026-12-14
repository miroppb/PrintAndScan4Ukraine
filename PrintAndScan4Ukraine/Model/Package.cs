using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PrintAndScan4Ukraine.Model
{
    public partial class Package : INotifyPropertyChanged, INotifyDataErrorInfo
    {
        // When true, RaisePropertyChanged will be a no-op. Use to avoid UI updates
        // during background operations (autosave) that would disrupt user input.
        [JsonIgnore]
        public bool SuppressNotify { get; set; } = false;

        // When true, edits to this package are tracked as unsaved changes. Only the
        // package the user is working on needs tracking, so packages loaded from the
        // API or cache are not marked dirty by their initial property values.
        [JsonIgnore]
        public bool TrackChanges { get; set; } = false;

        private void MarkModified()
        {
            if (TrackChanges)
                Modified = true;
        }

        public Package()
        {
            // The default collection never goes through the property setter, so
            // attach its change handlers here as well.
            AttachContents(_recipient_contents);
        }

        public int Id { get; set; }
        private string _PackageId = string.Empty;

        public string PackageId
        {
            get => _PackageId;
            set
            {
                if (_PackageId == value) return;
                _PackageId = value;
                RaisePropertyChanged();
            }
        }

        private string _Sender_Name = string.Empty;

        public string Sender_Name
        {
            get => _Sender_Name;
            set
            {
                if (_Sender_Name == value) return;
                _Sender_Name = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }


        private string _Sender_Address = string.Empty;

        public string Sender_Address
        {
            get => _Sender_Address;
            set
            {
                if (_Sender_Address == value) return;
                _Sender_Address = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }


        private string _Sender_Phone = string.Empty;

        public string Sender_Phone
        {
            get => _Sender_Phone;
            set
            {
                if (_Sender_Phone == value) return;
                _Sender_Phone = value;
                MarkModified();
                RaisePropertyChanged();
                ValidatePhone(nameof(Sender_Phone), value);
            }
        }

        private string? _Recipient_Name = string.Empty;

        public string? Recipient_Name
        {
            get => _Recipient_Name;
            set
            {
                if (_Recipient_Name == value) return;
                _Recipient_Name = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }

        private string? _Recipient_Address = string.Empty;

        public string? Recipient_Address
        {
            get => _Recipient_Address;
            set
            {
                if (_Recipient_Address == value) return;
                _Recipient_Address = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }

        private string? _Recipient_Phone = string.Empty;

        public string? Recipient_Phone
        {
            get => _Recipient_Phone;
            set
            {
                if (_Recipient_Phone == value) return;
                _Recipient_Phone = value;
                MarkModified();
                RaisePropertyChanged();
                ValidatePhone(nameof(Recipient_Phone), value);
            }
        }

        private double? _Weight = null;

        public double? Weight
        {
            get => _Weight;
            set
            {
                if (_Weight == value) return;
                _Weight = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }

        private double? _Value = null;
        public double? Value
        {
            get => _Value;
            set
            {
                if (_Value == value) return;
                _Value = value;
                MarkModified();
                if (value != null)
                    Total = ((double)value!).ToString("$0.00");
                RaisePropertyChanged();
            }
        }
        /// <summary>
        /// Serialized form of <see cref="Recipient_Contents"/>, kept for the
        /// API payloads and for backwards compatibility. It is a projection:
        /// edit the collection, not this string.
        /// </summary>
        [JsonIgnore]
        public string Contents => JsonConvert.SerializeObject(Recipient_Contents);

        private ObservableCollection<Contents> _recipient_contents = new();

        public ObservableCollection<Contents> Recipient_Contents
        {
            get => _recipient_contents;
            set
            {
                var newValue = value ?? new ObservableCollection<Contents>();
                if (ReferenceEquals(_recipient_contents, newValue)) return;

                DetachContents(_recipient_contents);
                _recipient_contents = newValue;
                AttachContents(_recipient_contents);
                RaisePropertyChanged();
            }
        }

        private void AttachContents(ObservableCollection<Contents> contents)
        {
            contents.CollectionChanged += RecipientContents_CollectionChanged;
            foreach (var item in contents)
                item.PropertyChanged += ContentsItem_PropertyChanged;
        }

        private void DetachContents(ObservableCollection<Contents> contents)
        {
            contents.CollectionChanged -= RecipientContents_CollectionChanged;
            foreach (var item in contents)
                item.PropertyChanged -= ContentsItem_PropertyChanged;
        }

        private void RecipientContents_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
                foreach (Contents item in e.OldItems)
                    item.PropertyChanged -= ContentsItem_PropertyChanged;

            if (e.NewItems != null)
                foreach (Contents item in e.NewItems)
                    item.PropertyChanged += ContentsItem_PropertyChanged;

            MarkModified();
        }

        private void ContentsItem_PropertyChanged(object? sender, PropertyChangedEventArgs e) => MarkModified();

        private string? _Total = "$0.00";

        public string? Total
        {
            get => _Total;
            set
            {
                _Total = value;
                RaisePropertyChanged();
            }
        }


        private bool _Delivery;

        public bool Delivery
        {
            get => _Delivery;
            set
            {
                if (_Delivery == value) return;
                _Delivery = value;
                MarkModified();
                RaisePropertyChanged();
            }
        }


        public bool Removed { get; set; } = false;

        // How many shipments to this receiver this History row stands for.
        // Set by the server when it collapses duplicates; never saved.
        [JsonIgnore]
        public int ShipmentCount { get; set; } = 1;

        [JsonIgnore]
        public bool HasMultipleShipments => ShipmentCount > 1;

        public bool Modified { get; internal set; } = false;

        public bool PackageIDModified { get; internal set; } = false;

        private string _NewPackageId = string.Empty;
        public string NewPackageId
        {
            get => _NewPackageId;
            set
            {
                if (_NewPackageId == value) return;
                _NewPackageId = value;
                if (IsPackageBeingEdited)
                    PackageIDModified = !string.Equals(value, PackageId, StringComparison.OrdinalIgnoreCase);
                RaisePropertyChanged();
            }
        }

        public bool IsPackageBeingEdited { get; set; } = false;

        public bool PackageIdValid { get; set; } = true;
        public bool PhoneNumbersValid => Sender_Phone?.Length <= 15 && Recipient_Phone?.Length <= 15 && !HasErrors;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
        {
            //Debug.WriteLine(
            //    $"{DateTime.Now:HH:mm:ss.fff} PropertyChanged: {propertyName}");

            if (SuppressNotify)
                return;

            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(propertyName));
        }
    }

    public class Package_less
    {
        public string PackageId { get; set; } = string.Empty;

        private string _Delivery = string.Empty;
        [Description("Доставка")]
        public string? Delivery
        {
            get => _Delivery;
            set
            {
                if (value != null)
                {
                    _Delivery = (value.ToLower() == "true" ? "✔" : "");
                }
            }
        }
        public string? Sender_Name { get; set; } = string.Empty;
        public string? Sender_Address { get; set; } = string.Empty;
        public string? Sender_Phone { get; set; } = string.Empty;
        [Description("Имя Получателя")]
        public string? Recipient_Name { get; set; } = string.Empty;
        [Description("Адрес Получателя")]
        public string? Recipient_Address { get; set; } = string.Empty;
        [Description("Телефон Получателя")]
        public string? Recipient_Phone { get; set; } = string.Empty;
        [Description("Наименование Вложений/Количество")]
        public string? Contents { get; set; } = string.Empty;
        [Description("Общий Вес")]
        public double? Weight { get; set; }
        [Description("Ценность")]
        public double? Value { get; set; }
        [Description("Статусы")]
        public string? Statuses { get; set; }
    }

    public class Contents : INotifyPropertyChanged
    {
        public Contents()
        {
        }

        private string _name = string.Empty;
        private int _amount;

        public string Name
        {
            get => _name;
            set
            {
                if (_name == value) return;
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }

        public int Amount
        {
            get => _amount;
            set
            {
                if (_amount == value) return;
                _amount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Amount)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public class PackageCache
    {
        public int Version { get; set; }
        public string? SyncToken { get; set; }
        public List<Package>? Packages { get; set; }
    }

    public class PackageSyncPage
    {
        public List<Package> Packages { get; set; } = new();
        public string? NextCursor { get; set; }
        public string? ServerTime { get; set; }
        public bool Success { get; set; } = true;
    }

    public class MissingPackages
    {
        public string Packageid { get; set; } = string.Empty;
        public bool InPackages { get; set; }
        public List<Package_Status>? Statuses { get; set; }
    }
}
