using System.Text.Json.Serialization;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.Core.Settings;

public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2
}

public sealed class AppSettings
{
    public WipeMode LastMode { get; set; } = WipeMode.File;
    public string FileAlgorithmId { get; set; } = AlgorithmCatalog.DefaultAlgorithmId;
    public string DriveAlgorithmId { get; set; } = AlgorithmCatalog.DefaultAlgorithmId;
    public bool ShowLegacyAlgorithms { get; set; } = false;
    public bool LimitSsdToSinglePass { get; set; } = true;
    public bool WipeNamesAndTimestamps { get; set; } = true;
    public bool WipeAlternateDataStreams { get; set; } = true;
    public int MaxConcurrentFiles { get; set; } = 4;
    public int SystemDriveReserveGb { get; set; } = 1;
    public bool CleanMftFreeRecords { get; set; } = true;
    public bool TrimAfterDriveWipe { get; set; } = true;
    public AppLanguage Language { get; set; } = AppLanguage.System;
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public bool AlwaysOnTop { get; set; } = false;
    public bool EnableLog { get; set; } = false;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }

    public void Normalize()
    {
        if (MaxConcurrentFiles < 1) MaxConcurrentFiles = 1;
        if (MaxConcurrentFiles > 32) MaxConcurrentFiles = 32;
        if (SystemDriveReserveGb < 0) SystemDriveReserveGb = 0;
        if (SystemDriveReserveGb > 10) SystemDriveReserveGb = 10;
        FileAlgorithmId = AlgorithmCatalog.GetById(FileAlgorithmId).Id;
        DriveAlgorithmId = AlgorithmCatalog.GetById(DriveAlgorithmId).Id;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class AppSettingsJsonContext : JsonSerializerContext
{
}

