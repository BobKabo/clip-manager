using ClipManager.Core.Storage;

namespace ClipManager.Core.Tests;

public class TempFilesTests
{
    [Fact]
    public async Task Retry_KeepsTrying_UntilWindowsLetsGo()
    {
        var calls = 0;
        var done = await TempFiles.RetryAsync(
            () =>
            {
                calls++;
                if (calls == 1)
                {
                    throw new IOException("wird von einem anderen Prozess verwendet");
                }

                if (calls == 2)
                {
                    throw new UnauthorizedAccessException();
                }
            },
            "a.part.mp4",
            TimeSpan.FromSeconds(30));
        Assert.True(done);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Retry_GivesUp_WithoutThrowing()
    {
        var calls = 0;
        var done = await TempFiles.RetryAsync(
            () =>
            {
                calls++;
                throw new IOException("bleibt gesperrt");
            },
            "a.part.mp4",
            TimeSpan.FromMilliseconds(100));
        Assert.False(done);
        Assert.InRange(calls, 2, 10);
    }

    [Fact]
    public async Task Missing_FileAndFolder_CountAsDeleted_AtOnce()
    {
        var missing = Path.Combine(Path.GetTempPath(), "clipmgr-gibt-es-nicht-" + Guid.NewGuid().ToString("N"));
        var calls = 0;
        Assert.True(await TempFiles.DeleteFileAsync(missing));
        Assert.True(await TempFiles.DeleteFileAsync(Path.Combine(missing, "a.mp4")));
        Assert.True(await TempFiles.RetryAsync(
            () =>
            {
                calls++;
                Directory.Delete(missing, recursive: true);
            },
            missing,
            TimeSpan.FromSeconds(30)));
        Assert.Equal(1, calls);
    }

    /// <summary>Unter Windows lässt sich eine offene Datei nicht löschen, unter Linux schon (dort gleich beim ersten Mal).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenFile_IsDeleted_AsSoonAsItIsClosed(bool wholeFolder)
    {
        var folder = Path.Combine(Path.GetTempPath(), "clipmgr-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "a.part.mp4");
        try
        {
            Task<bool> delete;
            await using (var open = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await open.WriteAsync(new byte[1000]);
                delete = wholeFolder ? TempFiles.DeleteFolderAsync(folder) : TempFiles.DeleteFileAsync(file);
                await Task.Delay(200);
            }

            Assert.True(await delete);
            Assert.False(File.Exists(file));
            Assert.Equal(!wholeFolder, Directory.Exists(folder));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
