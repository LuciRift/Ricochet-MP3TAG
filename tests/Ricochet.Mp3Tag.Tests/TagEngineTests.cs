using Ricochet.Mp3Tag.Core;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Tags;

namespace Ricochet.Mp3Tag.Tests;

public class TagEngineTests
{
    public static IEnumerable<object[]> Formats() =>
        new[] { "mp3", "m4a", "wma", "flac", "wav", "aiff", "tta" }.Select(f => new object[] { f });

    private static byte[] Png()
    {
        // A 1x1 PNG.
        return Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Fields_and_cover_survive_a_round_trip(string ext)
    {
        if (!File.Exists(Fixtures.Source(ext))) return; // encoder not available on this machine
        var path = Fixtures.Copy(ext);
        var engine = new TagEngine(new TagOptions());
        var file = engine.Read(path);
        Assert.Null(file.Error);

        file.Fields.Set("TITLE", "Ricochet Ünïcödé ✓");
        file.Fields.Set("ARTIST", ["Artist One", "Artist Two"]);
        file.Fields.Set("ALBUM", "The Album");
        file.Fields.Set("TRACK", "3/12");
        file.Fields.Set("YEAR", "2024");
        file.Fields.Set("GENRE", "Electronic");
        file.Fields.Set("COMMENT", "A comment");
        file.Fields.Set("ALBUMARTIST", "Various");
        file.Fields.Set("MY CUSTOM FIELD", "custom value");
        file.Covers = [new CoverArt(Png(), "image/png")];
        engine.Write(file);

        var again = engine.Read(path);
        Assert.Null(again.Error);
        Assert.Equal("Ricochet Ünïcödé ✓", again.Fields.First("TITLE"));
        Assert.Equal("The Album", again.Fields.First("ALBUM"));
        Assert.StartsWith("3", again.Fields.First("TRACK"));
        Assert.StartsWith("2024", again.Fields.First("YEAR"));
        Assert.Equal("Electronic", again.Fields.First("GENRE"));
        Assert.Contains("Artist One", again.Fields.Joined("ARTIST"));

        if (ext is not ("wav" or "tta") || true)
        {
            Assert.Equal("A comment", again.Fields.First("COMMENT"));
        }
        if (ext is "mp3" or "m4a" or "wma" or "flac" or "aiff" or "tta")
        {
            Assert.Equal("Artist Two", again.Fields.Get("ARTIST").Count > 1 ? again.Fields.Get("ARTIST")[1] : again.Fields.First("ARTIST").Split("; ").Last().Split('/').Last());
            Assert.Equal("custom value", again.Fields.First("MY CUSTOM FIELD"));
            Assert.Equal("Various", again.Fields.First("ALBUMARTIST"));
            Assert.Single(again.Covers);
            Assert.Equal(1, again.Covers[0].Width);
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Audio_properties_are_read(string ext)
    {
        if (!File.Exists(Fixtures.Source(ext))) return;
        var file = new TagEngine(new TagOptions()).Read(Fixtures.Copy(ext));
        Assert.Null(file.Error);
        Assert.InRange(file.Info.Duration.TotalSeconds, 0.5, 2.5);
        Assert.True(file.Info.SampleRate > 0);
    }

    [Fact]
    public void Mp3_writes_id3v24_when_asked()
    {
        var path = Fixtures.Copy("mp3");
        var engine = new TagEngine(new TagOptions { Id3v2Version = 4 });
        var file = engine.Read(path);
        file.Fields.Set("TITLE", "Four");
        engine.Write(file);
        var again = engine.Read(path);
        Assert.Contains("ID3v2.4", again.TagTypes);
        Assert.Contains("ID3v1", again.TagTypes);
        Assert.Equal("Four", again.Fields.First("TITLE"));
    }

    [Fact]
    public void Removing_tags_empties_the_file()
    {
        var path = Fixtures.Copy("mp3");
        var session = new Session(new TagOptions());
        var file = session.Engine.Read(path);
        file.Fields.Set("TITLE", "Gone soon");
        session.Engine.Write(file);
        session.RemoveTags([file]);
        Assert.Equal(string.Empty, session.Engine.Read(path).Fields.First("TITLE"));

        // And it can be undone.
        session.UndoLast();
        Assert.Equal("Gone soon", session.Engine.Read(path).Fields.First("TITLE"));
    }

    [Fact]
    public void Undo_restores_tags_and_redo_reapplies()
    {
        var path = Fixtures.Copy("flac");
        if (!File.Exists(Fixtures.Source("flac"))) return;
        var session = new Session(new TagOptions());
        var file = session.Engine.Read(path);
        session.Commit("set", [file], f =>
        {
            f.Fields.Set("TITLE", "First");
            return true;
        });
        session.Commit("set", [file], f =>
        {
            f.Fields.Set("TITLE", "Second");
            return true;
        });
        Assert.Equal("Second", session.Engine.Read(path).Fields.First("TITLE"));
        session.UndoLast();
        Assert.Equal("First", session.Engine.Read(path).Fields.First("TITLE"));
        session.RedoLast();
        Assert.Equal("Second", session.Engine.Read(path).Fields.First("TITLE"));
    }

    [Fact]
    public void Unsupported_files_report_an_error_instead_of_throwing()
    {
        var path = Path.Combine(Fixtures.NewFolder(), "broken.mp3");
        File.WriteAllText(path, "not audio at all");
        var file = new TagEngine(new TagOptions()).Read(path);
        Assert.NotNull(file.Error);
    }
}
