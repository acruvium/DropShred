namespace DropWipe.Core.Jobs;

public enum WipeMode
{
    File = 0,
    Drive = 1
}

public sealed record WipeJobItem(
    string TargetPath,
    string DisplayName,
    bool IsDirectory);

