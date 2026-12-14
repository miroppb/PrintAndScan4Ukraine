using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace PrintAndScan4Ukraine.Data.Dto
{
    /// <summary>
    /// Wire shapes returned by the FastAPI server. They mirror the JSON
    /// (snake_case columns, camelCase sync metadata) and are deliberately kept
    /// separate from the UI models so an API change only touches this file and
    /// <see cref="PackageMapper"/>.
    /// </summary>
    public sealed class PackageDto
    {
        public int Id { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public string? Sender_Name { get; set; }
        public string? Sender_Address { get; set; }
        public string? Sender_Phone { get; set; }
        public string? Recipient_Name { get; set; }
        public string? Recipient_Address { get; set; }
        public string? Recipient_Phone { get; set; }
        public double? Weight { get; set; }
        public double? Value { get; set; }
        public string? Contents { get; set; }
        public bool Delivery { get; set; }
        public bool Removed { get; set; }

        /// <summary>
        /// Number of shipments this row represents when History asks the server
        /// to collapse duplicates. Older servers omit it, so default to one.
        /// </summary>
        [JsonProperty("shipment_count")]
        public int ShipmentCount { get; set; } = 1;
    }

    public sealed class ContentsDto
    {
        public string Name { get; set; } = string.Empty;
        public int Amount { get; set; }
    }

    public sealed class PackageStatusDto
    {
        public int? Id { get; set; }
        public int? Createdbyuser { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public DateTime CreatedDate { get; set; }
        public int Status { get; set; }
    }

    public sealed class UserDto
    {
        public int Id { get; set; }
        public string ComputerName { get; set; } = string.Empty;
        public short Access { get; set; }
        public string? Comment { get; set; }
        public string? LastConnectedVersion { get; set; }
        public string? Lang { get; set; }
        public DateTime LastCheckin { get; set; }

        /// <summary>Only returned by old servers; kept for the migration path.</summary>
        public string? Api_key { get; set; }

        [JsonProperty("session_token")]
        public string? SessionToken { get; set; }

        [JsonProperty("session_expires")]
        public string? SessionExpires { get; set; }
    }

    public sealed class ExportDto
    {
        public int Id { get; set; }
        public string Filename { get; set; } = string.Empty;
        public DateTime Datetime { get; set; }
        public string Content { get; set; } = string.Empty;
    }

    public sealed class MissingPackageDto
    {
        public string Packageid { get; set; } = string.Empty;
        public bool InPackages { get; set; }
        public List<PackageStatusDto>? Statuses { get; set; }
    }

    public sealed class PackageSyncPageDto
    {
        public List<PackageDto> Packages { get; set; } = [];

        [JsonProperty("nextCursor")]
        public string? NextCursor { get; set; }

        [JsonProperty("serverTime")]
        public string? ServerTime { get; set; }
    }
}
