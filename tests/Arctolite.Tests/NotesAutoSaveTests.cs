using Arctolite.Core.Apps.Notes;

namespace Arctolite.Tests;

public class NotesAutoSaveTests
{
    static readonly DateTime Now = new(2026, 12, 7, 15, 30, 12);

    [Theory]
    [InlineData("Shopping list\nmilk\neggs", "Shopping list")]
    [InlineData("\n\n   \n# Trip to Rome\nday 1", "Trip to Rome")]
    [InlineData("- [ ] call mum", "call mum")]
    [InlineData("a/b: c?\r\nrest", "a b c")]
    [InlineData("ends with dots...", "ends with dots")]
    [InlineData("CON", "Note 2026-12-07 15.30.12")]
    [InlineData("", "Note 2026-12-07 15.30.12")]
    [InlineData("   \n\t\n", "Note 2026-12-07 15.30.12")]
    [InlineData("###", "Note 2026-12-07 15.30.12")]
    public void Untitled_notes_are_named_after_their_first_line(string text, string expected) =>
        Assert.Equal(expected, NoteAutoSave.BaseName(text, Now));

    [Fact]
    public void Long_first_lines_are_cut_at_a_word()
    {
        var name = NoteAutoSave.BaseName("This is a really quite long first line that goes on and on about nothing much at all", Now);
        Assert.True(name.Length <= NoteAutoSave.MaxNameLength);
        Assert.StartsWith("This is a really quite long first line", name);
        Assert.False(name.EndsWith(' '));
        var noSpaces = NoteAutoSave.BaseName(new string('x', 200), Now);
        Assert.Equal(NoteAutoSave.MaxNameLength, noSpaces.Length);
    }

    [Fact]
    public void Taken_names_get_a_number()
    {
        var taken = new HashSet<string> { Path.Combine("d", "Ideas.md"), Path.Combine("d", "Ideas (2).md") };
        Assert.Equal(Path.Combine("d", "Ideas (3).md"), NoteAutoSave.UniquePath("d", "Ideas", ".md", taken.Contains));
        Assert.Equal(Path.Combine("d", "New.md"), NoteAutoSave.UniquePath("d", "New", ".md", taken.Contains));
    }

    [Fact]
    public void Only_untitled_tabs_with_text_get_a_file()
    {
        Assert.True(NoteAutoSave.ShouldAutoName(hasPath: false, isLocked: false, "hello"));
        Assert.False(NoteAutoSave.ShouldAutoName(hasPath: false, isLocked: false, "  \n "));
        Assert.False(NoteAutoSave.ShouldAutoName(hasPath: true, isLocked: false, "hello"));
        Assert.False(NoteAutoSave.ShouldAutoName(hasPath: false, isLocked: true, "hello"));
    }

    [Fact]
    public void Closing_asks_only_when_autosave_could_not_save()
    {
        Assert.False(NoteAutoSave.AskOnClose(dirty: true, emptyUntitled: false, autoSaved: true));
        Assert.True(NoteAutoSave.AskOnClose(dirty: true, emptyUntitled: false, autoSaved: false));
        Assert.False(NoteAutoSave.AskOnClose(dirty: true, emptyUntitled: true, autoSaved: false));
        Assert.False(NoteAutoSave.AskOnClose(dirty: false, emptyUntitled: false, autoSaved: false));
    }

    [Fact]
    public void Debounce_saves_a_second_after_typing_stops()
    {
        var d = new AutoSaveDebounce();
        Assert.False(d.Pending);
        Assert.False(d.IsDue(Now));
        d.Changed(Now);
        Assert.True(d.Pending);
        Assert.False(d.IsDue(Now.AddMilliseconds(500)));
        d.Changed(Now.AddMilliseconds(800)); // still typing: the second starts again
        Assert.False(d.IsDue(Now.AddMilliseconds(1500)));
        Assert.True(d.IsDue(Now.AddMilliseconds(1800)));
        d.Saved();
        Assert.False(d.Pending);
        Assert.False(d.IsDue(Now.AddSeconds(5)));
    }

    [Fact]
    public void Debounce_saves_during_long_typing_too()
    {
        var d = new AutoSaveDebounce(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
        for (int ms = 0; ms <= 9500; ms += 500)
        {
            d.Changed(Now.AddMilliseconds(ms));
            Assert.False(d.IsDue(Now.AddMilliseconds(ms + 100)));
        }
        d.Changed(Now.AddSeconds(10));
        Assert.True(d.IsDue(Now.AddSeconds(10).AddMilliseconds(100))); // ten seconds since the first unsaved change
    }
}
