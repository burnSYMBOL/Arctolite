using Arctolite.Core.Files;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class FileSortChoiceTests
{
    [Fact]
    public void New_sort_starts_in_its_usual_direction_and_retap_flips()
    {
        var fs = new FilesSettings();
        FileSortChoice.Tap(fs, FilesSort.Date);
        Assert.Equal(FilesSort.Date, fs.Sort);
        Assert.True(fs.SortDescending);
        FileSortChoice.Tap(fs, FilesSort.Date);
        Assert.False(fs.SortDescending);
        FileSortChoice.Tap(fs, FilesSort.Type);
        Assert.Equal(FilesSort.Type, fs.Sort);
        Assert.False(fs.SortDescending);
        FileSortChoice.Tap(fs, FilesSort.Size);
        Assert.True(fs.SortDescending);
    }

    [Fact]
    public void Describes_the_choice()
    {
        var fs = new FilesSettings { Sort = FilesSort.Date, SortDescending = true };
        Assert.Equal("Sorted by Date modified, newest first", FileSortChoice.Describe(fs));
        fs.Sort = FilesSort.Name; fs.SortDescending = false;
        Assert.Equal("Sorted by Name, A to Z", FileSortChoice.Describe(fs));
        Assert.Equal(4, FileSortChoice.All.Length);
    }
}
