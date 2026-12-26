using ClipManager.Core.Library;

namespace ClipManager.Core.Tests;

public class PageOfTests
{
    [Fact]
    public void PageOf_FindsPageOfClip_IgnoringCase()
    {
        var clips = Enumerable.Range(0, 95)
            .Select(i => new ClipFile($@"C:\Clips\clip{i}.mp4", @"C:\Clips", 1, DateTime.UtcNow))
            .ToList();
        Assert.Equal(0, LibraryQuery.PageOf(clips, @"C:\Clips\clip0.mp4", 40));
        Assert.Equal(1, LibraryQuery.PageOf(clips, @"c:\clips\CLIP40.mp4", 40));
        Assert.Equal(2, LibraryQuery.PageOf(clips, @"C:\Clips\clip89.mp4", 40));
        Assert.Null(LibraryQuery.PageOf(clips, @"C:\Clips\weg.mp4", 40));
    }
}

public class FillColumnsTests
{
    [Theory]
    [InlineData(1360, 4, 322)] // 4 Kacheln, 3 Abstände zu 24
    [InlineData(1120, 4, 262)]
    [InlineData(1119, 3, 357)] // etwas schmaler: eine weniger, dafür breiter
    [InlineData(200, 1, 200)]  // nur eine Spalte
    public void FillColumns_FillsWidth(double width, int columns, double tile)
    {
        var (c, w) = LibraryQuery.FillColumns(width, 280, 24);
        Assert.Equal(columns, c);
        Assert.Equal(tile, w, 3);
        Assert.Equal(width, (c * w) + ((c - 1) * 24), 3);
        Assert.Equal(columns, LibraryQuery.PageSizeFor(width, 280, 1));
    }
}
