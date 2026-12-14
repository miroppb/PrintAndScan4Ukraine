using miroppb;
using Newtonsoft.Json;
using PrintAndScan4Ukraine.Data.Dto;
using PrintAndScan4Ukraine.Model;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace PrintAndScan4Ukraine.Data
{
    /// <summary>
    /// The single place where wire DTOs become UI models. Handles the
    /// PascalCase/snake_case differences, the serialized <c>contents</c>
    /// column and the defaults that the UI relies on.
    /// </summary>
    public static class PackageMapper
    {
        // --- Contents ---------------------------------------------------------

        public static ObservableCollection<Contents> ParseContents(string? contents)
        {
            if (string.IsNullOrWhiteSpace(contents))
                return [];

            try
            {
                var items = JsonConvert.DeserializeObject<List<ContentsDto>>(contents);
                if (items == null)
                    return [];

                return new ObservableCollection<Contents>(
                    items.Select(i => new Contents { Name = i.Name ?? string.Empty, Amount = i.Amount }));
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Failed to parse package contents");
                return [];
            }
        }

        public static string SerializeContents(IEnumerable<Contents>? contents)
            => JsonConvert.SerializeObject(contents ?? Enumerable.Empty<Contents>());

        // --- Packages ---------------------------------------------------------

        public static Package ToModel(PackageDto dto) => new()
        {
            Id = dto.Id,
            PackageId = dto.PackageId ?? string.Empty,
            Sender_Name = dto.Sender_Name ?? string.Empty,
            Sender_Address = dto.Sender_Address ?? string.Empty,
            Sender_Phone = dto.Sender_Phone ?? string.Empty,
            Recipient_Name = dto.Recipient_Name ?? string.Empty,
            Recipient_Address = dto.Recipient_Address ?? string.Empty,
            Recipient_Phone = dto.Recipient_Phone ?? string.Empty,
            Weight = dto.Weight,
            Value = dto.Value,
            Delivery = dto.Delivery,
            Removed = dto.Removed,
            ShipmentCount = dto.ShipmentCount,
            Recipient_Contents = ParseContents(dto.Contents)
        };

        public static List<Package> ToModels(IEnumerable<PackageDto>? dtos)
            => dtos == null ? [] : dtos.Select(ToModel).ToList();

        // --- Statuses ---------------------------------------------------------

        public static Package_Status ToModel(PackageStatusDto dto) => new()
        {
            Id = dto.Id,
            Createdbyuser = dto.Createdbyuser,
            PackageId = dto.PackageId ?? string.Empty,
            CreatedDate = dto.CreatedDate,
            Status = dto.Status
        };

        public static List<Package_Status> ToModels(IEnumerable<PackageStatusDto>? dtos)
            => dtos == null ? [] : dtos.Select(ToModel).ToList();

        // --- Users ------------------------------------------------------------

        public static Users ToModel(UserDto dto) => new()
        {
            Id = dto.Id,
            ComputerName = dto.ComputerName ?? string.Empty,
            Access = (Access)dto.Access,
            Comment = dto.Comment ?? string.Empty,
            LastConnectedVersion = dto.LastConnectedVersion ?? string.Empty,
            Lang = dto.Lang ?? string.Empty,
            LastCheckin = dto.LastCheckin,
            Api_key = dto.Api_key ?? string.Empty
        };

        public static List<Users> ToModels(IEnumerable<UserDto>? dtos)
            => dtos == null ? [] : dtos.Select(ToModel).ToList();

        // --- Exports ----------------------------------------------------------

        public static Export ToModel(ExportDto dto) => new()
        {
            Id = dto.Id,
            Filename = dto.Filename ?? string.Empty,
            Datetime = dto.Datetime,
            Content = dto.Content ?? string.Empty
        };

        public static List<Export> ToModels(IEnumerable<ExportDto>? dtos)
            => dtos == null ? [] : dtos.Select(ToModel).ToList();

        // --- Missing packages -------------------------------------------------

        public static MissingPackages ToModel(MissingPackageDto dto) => new()
        {
            Packageid = dto.Packageid ?? string.Empty,
            InPackages = dto.InPackages,
            Statuses = ToModels(dto.Statuses)
        };

        public static List<MissingPackages> ToModels(IEnumerable<MissingPackageDto>? dtos)
            => dtos == null ? [] : dtos.Select(ToModel).ToList();

        // --- Sync page --------------------------------------------------------

        public static PackageSyncPage ToModel(PackageSyncPageDto dto) => new()
        {
            Packages = ToModels(dto.Packages),
            NextCursor = dto.NextCursor,
            ServerTime = dto.ServerTime
        };
    }
}
