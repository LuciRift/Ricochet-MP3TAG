using Ricochet.Mp3Tag.Core.Sources;
using Xunit;

namespace Ricochet.Mp3Tag.Tests;

public class SourceTests
{
    [Fact]
    public void DiscIdFollowsTheFreedbAlgorithm()
    {
        var (id, offsets, seconds) = FreedbSource.DiscId([TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)]);
        Assert.Equal(new[] { 150, 4650, 9150 }, offsets);
        Assert.Equal(182, seconds);
        // digit sums 2 + 8 + 5 = 15, playing time 180 s, 3 tracks
        Assert.Equal("0f00b403", id);
    }

    [Fact]
    public void XmcdRecordIsParsed()
    {
        const string xmcd = """
            # xmcd
            DISCID=0f00b403
            DTITLE=Various Artists / Night Drive
            DYEAR=1999
            DGENRE=Electronic
            TTITLE0=Alpha / First
            TTITLE1=Beta / Sec
            TTITLE1=ond
            TTITLE2=Gamma / Third
            EXTD=Line one\nLine two
            """;
        var release = FreedbSource.Parse(xmcd);
        Assert.Equal("Night Drive", release.Album.First("ALBUM"));
        Assert.Equal("1999", release.Album.First("YEAR"));
        Assert.Equal("Line one\nLine two", release.Album.First("COMMENT"));
        Assert.Equal(3, release.Tracks.Count);
        Assert.Equal("Second", release.Tracks[1].First("TITLE"));
        Assert.Equal("Beta", release.Tracks[1].First("ARTIST"));
        Assert.Equal("3/3", release.Tracks[2].First("TRACK"));
    }

    [Fact]
    public void ParserScriptReadsAnHtmlTracklist()
    {
        const string html = """
            <html><body>
            <h1 class="album">Night Drive</h1>
            <span class="year">Released 1999</span>
            <ol>
            <li><b>First</b> 3:01</li>
            <li><b>Second</b> 4:12</li>
            </ol>
            </body></html>
            """;
        const string script = """
            # album
            OutputTo "ALBUM"
            FindLine "class=\"album\""
            FindInLine ">"
            SayUntil "<"
            OutputTo "YEAR"
            FindLine "class=\"year\""
            SayNextNumber
            OutputTo "TRACKS"
            FindLine "<ol>"
            MoveLine 1
            Do
              FindInLine "<b>"
              OutputTo "TRACKS"
              SayUntil "</b>"
              Say "|"
              OutputTo "_LENGTH"
              FindInLine "</b>"
              SayUntil "<"
              Say "|"
              MoveLine 1
            While "<li>" 99
            """;
        var parser = new ParserScript(script, html, _ => null);
        parser.Run();
        Assert.Equal("Night Drive", parser.Output("ALBUM"));
        Assert.Equal("1999", parser.Output("YEAR"));
        Assert.Equal("First|Second|", parser.Output("TRACKS"));
        Assert.Equal("3:01|4:12|", parser.Output("_LENGTH"));
    }

    [Fact]
    public void ParserScriptIfElseAndReplace()
    {
        const string script = """
            Replace "foo" "bar"
            OutputTo "A"
            If "bar"
              Say "yes"
            Else
              Say "no"
            Endif
            IfNot "bar"
              Say "never"
            Endif
            """;
        var parser = new ParserScript(script, "foo line", _ => null);
        parser.Run();
        Assert.Equal("yes", parser.Output("A"));
    }

    [Fact]
    public void ParserScriptMissingFindLineFails()
    {
        var parser = new ParserScript("FindLine \"absent\"", "text", _ => null);
        Assert.Throws<ParserScriptException>(parser.Run);
    }

    [Fact]
    public void ParserScriptJsonMode()
    {
        const string json = """
            {"title":"Night Drive","year":1999,
             "artists":[{"name":"Alpha"},{"name":"Beta"}],
             "tracks":[{"title":"First","n":1},{"title":"Second","n":2}]}
            """;
        const string script = """
            json "on"
            OutputTo "ALBUM"
            json_select "title"
            SayRest
            OutputTo "YEAR"
            json_select "year"
            SayRest
            OutputTo "ARTIST"
            json_select_many "artists" "name" ", " " & "
            SayRest
            json_foreach "tracks"
              OutputTo "TITLE"
              json_select "title"
              SayRest
              Say "|"
              OutputTo "TRACK"
              json_foreach_counter 2
              SayRest
              Say "|"
            json_foreach_end
            """;
        var parser = new ParserScript(script, json, _ => null);
        parser.Run();
        Assert.Equal("Night Drive", parser.Output("ALBUM"));
        Assert.Equal("1999", parser.Output("YEAR"));
        Assert.Equal("Alpha & Beta", parser.Output("ARTIST"));
        Assert.Equal("First|Second|", parser.Output("TITLE"));
        Assert.Equal("01|02|", parser.Output("TRACK"));
    }

    [Fact]
    public void SrcFileIsLoaded()
    {
        var dir = Fixtures.NewFolder();
        var path = Path.Combine(dir, "Test.src");
        File.WriteAllText(path, """
            [Name]=Test Source
            [IndexUrl]=https://example.invalid/search?q=%s
            [AlbumUrl]=https://example.invalid
            [WordSeparator]=+
            [IndexFormat]=%_url%|%artist%|%album%
            [SearchBy]=Artist and album||$if2(%albumartist%,%artist%) %album%||%s
            [ParserScriptIndex]=...
            OutputTo ""
            SayRest
            [ParserScriptAlbum]=...
            Say "x"
            """);
        var def = WebSourceDefinition.Load(path);
        Assert.Equal("Test Source", def.Name);
        Assert.Equal("%_url%|%artist%|%album%", def.IndexFormat);
        Assert.Contains("SayRest", def.IndexScript);
        Assert.Contains("Say \"x\"", def.AlbumScript);
        Assert.Single(def.SearchBy);
        Assert.Equal("Artist and album", def.SearchBy[0].Label);
    }
}
