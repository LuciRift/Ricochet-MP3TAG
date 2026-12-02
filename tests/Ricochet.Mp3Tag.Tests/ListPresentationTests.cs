using Ricochet.Mp3Tag.Core.Model;

namespace Ricochet.Mp3Tag.Tests;

public class ListPresentationTests
{
    [Theory]
    [InlineData(0, 0, false, "", ListState.Empty)]
    [InlineData(0, 0, true, "", ListState.Loading)]
    [InlineData(7, 7, true, "", ListState.Files)]
    [InlineData(7, 3, false, "rock", ListState.Files)]
    [InlineData(7, 0, false, "rock", ListState.NoMatches)]
    [InlineData(7, 0, false, "  ", ListState.Files)]
    [InlineData(0, 0, false, "rock", ListState.Empty)]
    public void Picks_the_state(int total, int shown, bool loading, string filter, ListState expected)
    {
        Assert.Equal(expected, ListPresentation.State(total, shown, loading, filter));
    }

    [Fact]
    public void Splits_a_short_path_into_every_step()
    {
        var crumbs = ListPresentation.Crumbs(@"C:\Music\Night Drive");
        Assert.Equal(["C:", "Music", "Night Drive"], crumbs.Select(c => c.Name));
        Assert.Equal([@"C:\", @"C:\Music", @"C:\Music\Night Drive"], crumbs.Select(c => c.Path));
    }

    [Fact]
    public void Folds_a_long_path_behind_one_ellipsis()
    {
        var crumbs = ListPresentation.Crumbs(@"C:\Users\me\Music\Albums\2024\Night Drive\", keep: 4);
        Assert.Equal(["C:", ListPresentation.Ellipsis, "Albums", "2024", "Night Drive"], crumbs.Select(c => c.Name));
        // The ellipsis opens the deepest folder it hides.
        Assert.Equal(@"C:\Users\me\Music", crumbs[1].Path);
    }

    [Fact]
    public void Keeps_a_network_share_as_one_root()
    {
        var crumbs = ListPresentation.Crumbs(@"\\nas\media\Music");
        Assert.Equal([@"\\nas\media", "Music"], crumbs.Select(c => c.Name));
        Assert.Equal(@"\\nas\media\Music", crumbs[^1].Path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Has_no_steps_without_a_folder(string? folder)
    {
        Assert.Empty(ListPresentation.Crumbs(folder));
    }

    [Fact]
    public void Shows_a_name_that_is_not_a_path_as_one_step_that_cannot_open()
    {
        var crumb = Assert.Single(ListPresentation.Crumbs("Files"));
        Assert.Equal("Files", crumb.Name);
        Assert.Null(crumb.Path);
    }

    [Fact]
    public void Summarises_count_length_and_size()
    {
        var a = new AudioFile(@"C:\m\a.mp3") { Info = new AudioInfo { Duration = TimeSpan.FromSeconds(65) } };
        var b = new AudioFile(@"C:\m\b.mp3") { Info = new AudioInfo { Duration = TimeSpan.FromSeconds(10) } };
        var summary = ListPresentation.Summary([a, b]);
        Assert.StartsWith("2 files · ", summary);
        Assert.Contains("1:15", summary);
        Assert.Equal("1 file · ", ListPresentation.Summary([a])[..9]);
    }
}
