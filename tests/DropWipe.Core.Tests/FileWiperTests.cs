using System.Runtime.InteropServices;
using System.Text;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Files;
using DropWipe.Core.Jobs;
using DropWipe.Core.Settings;
using Xunit;

namespace DropWipe.Core.Tests;

public class FileWiperTests : IDisposable
{
    private readonly string _sandboxDir;
    private readonly FileWiper _wiper = new();
    private readonly AppSettings _settings = new() { LimitSsdToSinglePass = false };

    public FileWiperTests()
    {
        _sandboxDir = Path.Combine(Path.GetTempPath(), "DropWipeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandboxDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_sandboxDir))
                Directory.Delete(_sandboxDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task WipeAsync_ZeroByteAndSmallAndMultiClusterFiles_DeletesCompletely()
    {
        string zeroFile = Path.Combine(_sandboxDir, "empty.txt");
        string smallFile = Path.Combine(_sandboxDir, "small_resident.txt");
        string bigFile = Path.Combine(_sandboxDir, "multi_cluster.bin");

        File.WriteAllBytes(zeroFile, []);
        File.WriteAllText(smallFile, "SECRET_MARKER_TINY");
        File.WriteAllBytes(bigFile, new byte[128 * 1024 + 123]);

        var result = await _wiper.WipeAsync(
            [zeroFile, smallFile, bigFile],
            AlgorithmCatalog.Random1Verify,
            _settings);

        Assert.Equal(3, result.SucceededCount);
        Assert.Equal(0, result.FailedCount);
        Assert.False(File.Exists(zeroFile));
        Assert.False(File.Exists(smallFile));
        Assert.False(File.Exists(bigFile));
        // Confirm no renamed remnants remain in _sandboxDir
        Assert.Empty(Directory.GetFiles(_sandboxDir));
    }

    [Fact]
    public async Task WipeAsync_LargeFileWithSampleVerification_VerifiesSamplesAndDeletes()
    {
        string largeFile = Path.Combine(_sandboxDir, "sample_verify_2mb.bin");
        File.WriteAllBytes(largeFile, new byte[2 * 1024 * 1024 + 513]);

        var ranges = SampleVerificationHelper.GetSampleRanges(2 * 1024 * 1024 + 513);
        Assert.True(ranges.Count >= 5);
        Assert.Equal(0, ranges[0].Offset);

        var result = await _wiper.WipeAsync([largeFile], AlgorithmCatalog.Random1Verify, _settings);

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(0, result.FailedCount);
        Assert.False(File.Exists(largeFile));
    }

    [Fact]
    public async Task WipeAsync_ReadOnlyFile_DeletesSuccessfully()
    {
        string roFile = Path.Combine(_sandboxDir, "readonly.txt");
        File.WriteAllText(roFile, "READONLY_SECRET");
        File.SetAttributes(roFile, FileAttributes.ReadOnly);

        var result = await _wiper.WipeAsync([roFile], AlgorithmCatalog.Zero1, _settings);

        Assert.Equal(1, result.SucceededCount);
        Assert.False(File.Exists(roFile));
    }

    [Fact]
    public async Task WipeAsync_InUseFile_FailsWithInUseAndLeavesFileIntact()
    {
        string lockedFile = Path.Combine(_sandboxDir, "locked.txt");
        File.WriteAllText(lockedFile, "DO_NOT_DELETE");

        using var fs = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = await _wiper.WipeAsync([lockedFile], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(0, result.SucceededCount);
        Assert.Equal(1, result.FailedCount);
        Assert.Single(result.Issues);
        Assert.Equal(FailureReason.InUse, result.Issues[0].Reason);
        Assert.True(File.Exists(lockedFile));
    }

    [Fact]
    public async Task WipeAsync_ProtectedPath_IsRejected()
    {
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var result = await _wiper.WipeAsync([winDir], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(0, result.SucceededCount);
        Assert.Equal(1, result.FailedCount);
        Assert.Equal(FailureReason.ProtectedPath, result.Issues[0].Reason);
    }

    [Fact]
    public async Task WipeAsync_HardLink_IsSkippedAndSiblingPreserved()
    {
        string original = Path.Combine(_sandboxDir, "hard_a.txt");
        string link = Path.Combine(_sandboxDir, "hard_b.txt");
        File.WriteAllText(original, "SHARED_CONTENT");

        if (!CreateHardLinkW(link, original, nint.Zero))
            return; // Filesystem doesn't support hardlinks

        var result = await _wiper.WipeAsync([link], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(0, result.SucceededCount);
        Assert.Equal(0, result.FailedCount);
        Assert.Equal(1, result.NoticeCount);
        Assert.Equal(FailureReason.HardLink, result.Issues[0].Reason);
        Assert.True(File.Exists(link));
        Assert.Equal("SHARED_CONTENT", File.ReadAllText(original));
    }

    [Fact]
    public async Task WipeAsync_AlternateDataStream_IsWipedWithMainFile()
    {
        string file = Path.Combine(_sandboxDir, "with_ads.txt");
        File.WriteAllText(file, "main stream content");
        string adsPath = file + ":secret_ads";
        try
        {
            File.WriteAllText(adsPath, "hidden ads secret");
        }
        catch
        {
            return; // Non-NTFS temp drive
        }

        var streams = StreamEnumerator.GetAlternateDataStreams(PathGuard.ToExtendedPath(file));
        Assert.Contains(streams, s => s.StreamName.Contains("secret_ads", StringComparison.OrdinalIgnoreCase));

        var result = await _wiper.WipeAsync([file], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(1, result.SucceededCount);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task WipeAsync_LongPathOver260Chars_DeletesSuccessfully()
    {
        string deep = _sandboxDir;
        for (int i = 0; i < 6; i++)
            deep = Path.Combine(deep, new string((char)('a' + i), 45));

        Directory.CreateDirectory(PathGuard.ToExtendedPath(deep));
        string longFile = Path.Combine(deep, "deep_secret_file.txt");
        Assert.True(longFile.Length > 260);
        File.WriteAllText(PathGuard.ToExtendedPath(longFile), "LONG_PATH_SECRET");

        string firstDeep = Directory.GetDirectories(_sandboxDir).Single();
        var res2 = await _wiper.WipeAsync([firstDeep], AlgorithmCatalog.Zero1, _settings);

        Assert.True(res2.SucceededCount >= 2); // file + directories
        Assert.Equal(0, res2.FailedCount);
        Assert.False(Directory.Exists(firstDeep));
    }

    [Fact]
    public async Task WipeAsync_SymbolicLink_DeletesOnlyLinkAndPreservesTarget()
    {
        string target = Path.Combine(_sandboxDir, "target_keep.txt");
        string link = Path.Combine(_sandboxDir, "link_remove.txt");
        File.WriteAllText(target, "KEEP_TARGET_DATA");

        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (UnauthorizedAccessException)
        {
            return; // Developer Mode / SeCreateSymbolicLinkPrivilege not available
        }
        catch (IOException)
        {
            return;
        }

        var result = await _wiper.WipeAsync([link], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(1, result.SucceededCount);
        Assert.False(File.Exists(link));
        Assert.True(File.Exists(target));
        Assert.Equal("KEEP_TARGET_DATA", File.ReadAllText(target));
    }

    [Fact]
    public async Task WipeAsync_CancelledMidFile_TruncatesAndDeletesCurrentFile()
    {
        string f1 = Path.Combine(_sandboxDir, "cancel1.bin");
        File.WriteAllBytes(f1, new byte[24 * 1024 * 1024]);

        using var cts = new CancellationTokenSource();
        var progress = new Progress<WipeProgress>(p =>
        {
            if (p.BytesProcessed > 0 && !cts.IsCancellationRequested)
                cts.Cancel();
        });

        var result = await _wiper.WipeAsync([f1], AlgorithmCatalog.Dod3, _settings, progress, cts.Token);

        // If 100ms progress tick fired before Dod3 finished, WasCancelled is true; either way f1 must be deleted cleanly.
        Assert.False(File.Exists(f1));
        Assert.Empty(Directory.GetFiles(_sandboxDir));
    }

    [Fact]
    public async Task WipeAsync_DirectoryTree_DeletesAllFilesAndFoldersBottomUp()
    {
        string root = Path.Combine(_sandboxDir, "tree");
        string sub1 = Path.Combine(root, "sub1");
        string sub2 = Path.Combine(sub1, "sub2");
        Directory.CreateDirectory(sub2);
        File.WriteAllText(Path.Combine(root, "r.txt"), "1");
        File.WriteAllText(Path.Combine(sub1, "s1.txt"), "2");
        File.WriteAllText(Path.Combine(sub2, "s2.txt"), "3");

        var result = await _wiper.WipeAsync([root], AlgorithmCatalog.Dod3, _settings);

        Assert.Equal(6, result.SucceededCount); // 3 files + 3 dirs
        Assert.Equal(0, result.FailedCount);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task WipeSession_DynamicEnqueueWhileRunning_ProcessesAllItems()
    {
        string f1 = Path.Combine(_sandboxDir, "dyn1.bin");
        string f2 = Path.Combine(_sandboxDir, "dyn2.bin");
        File.WriteAllBytes(f1, new byte[64 * 1024]);
        File.WriteAllBytes(f2, new byte[64 * 1024]);

        var session = _wiper.CreateSession(AlgorithmCatalog.Random1, _settings);
        session.EnqueuePaths([f1]);
        var task = session.RunAsync();
        session.EnqueuePaths([f2]);
        session.CompleteAdding();

        var result = await task;
        Assert.Equal(2, result.SucceededCount);
        Assert.False(File.Exists(f1));
        Assert.False(File.Exists(f2));
    }

    [Fact]
    public async Task WipeAsync_NameEndingWithDot_DoesNotTouchSiblingWithoutDot()
    {
        string keep = Path.Combine(_sandboxDir, "report");
        string dotted = keep + ".";
        File.WriteAllText(keep, "KEEP");
        File.WriteAllText(@"\\?\" + dotted, "DELETE");

        var result = await _wiper.WipeAsync([dotted], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal("KEEP", File.ReadAllText(keep));
        Assert.False(File.Exists(@"\\?\" + dotted));
    }

    [Fact]
    public async Task WipeAsync_FolderWithSkippedFile_KeepsItsName()
    {
        string folder = Path.Combine(_sandboxDir, "MyPhotos");
        Directory.CreateDirectory(folder);
        string original = Path.Combine(_sandboxDir, "shared.txt");
        string link = Path.Combine(folder, "linked.txt");
        File.WriteAllText(original, "SHARED_CONTENT");
        if (!CreateHardLinkW(link, original, nint.Zero))
            return; // Filesystem doesn't support hardlinks

        var result = await _wiper.WipeAsync([folder], AlgorithmCatalog.Random1, _settings);

        Assert.Equal(1, result.NoticeCount);
        Assert.True(File.Exists(link));
    }

    [Fact]
    public async Task WipeSession_PathsAddedWhileFinishing_AreNotLost()
    {
        string f1 = Path.Combine(_sandboxDir, "late1.bin");
        string f2 = Path.Combine(_sandboxDir, "late2.bin");
        File.WriteAllBytes(f1, new byte[1000]);
        File.WriteAllBytes(f2, new byte[1000]);

        IEnumerable<string> SlowExpansion()
        {
            Thread.Sleep(500);
            yield return f2;
        }

        var session = _wiper.CreateSession(AlgorithmCatalog.Random1, _settings);
        session.EnqueuePaths([f1]);
        session.CompleteAdding();
        var adding = Task.Run(() => session.EnqueuePaths(SlowExpansion()));
        Thread.Sleep(100);
        var result = await session.RunAsync();

        Assert.True(await adding);
        Assert.Equal(2, result.SucceededCount);
        Assert.False(File.Exists(f2));
        Assert.False(session.EnqueuePaths([f1])); // finished: the caller must start a new session
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, nint lpSecurityAttributes);
}
