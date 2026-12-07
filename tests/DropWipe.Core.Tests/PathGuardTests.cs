using DropWipe.Core.Files;
using Xunit;

namespace DropWipe.Core.Tests;

public class PathGuardTests
{
    [Fact]
    public void IsProtectedPath_BlocksSystemAndRootAndProfileAndAppDir()
    {
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string root = Path.GetPathRoot(winDir)!;

        Assert.True(PathGuard.IsProtectedPath(root));
        Assert.True(PathGuard.IsProtectedPath(winDir));
        Assert.True(PathGuard.IsProtectedPath(Path.Combine(winDir, "System32", "notepad.exe")));
        Assert.True(PathGuard.IsProtectedPath(progFiles));
        Assert.True(PathGuard.IsProtectedPath(userProfile));

        string customAppDir = @"E:\Tools\DropWipe";
        Assert.True(PathGuard.IsProtectedPath(customAppDir, customAppDir));
        Assert.True(PathGuard.IsProtectedPath(@"E:\Tools", customAppDir));
    }

    [Fact]
    public void IsProtectedPath_AllowsNormalUserSubfoldersAndWorkFiles()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string docFile = Path.Combine(userProfile, "Documents", "secret_temp_file.txt");

        Assert.False(PathGuard.IsProtectedPath(docFile, @"C:\SomeOtherAppDir"));
        Assert.False(PathGuard.IsProtectedPath(@"E:\Projects\TempScratch\data.bin", @"C:\SomeOtherAppDir"));
    }

    [Fact]
    public void ToExtendedPath_HandlesLocalAndUncPaths()
    {
        Assert.Equal(@"\\?\C:\folder\file.txt", PathGuard.ToExtendedPath(@"C:\folder\file.txt"));
        Assert.Equal(@"\\?\UNC\server\share\file.txt", PathGuard.ToExtendedPath(@"\\server\share\file.txt"));
    }
}

