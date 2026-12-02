using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;

namespace Ricochet.Mp3Tag.Tests;

public class ScriptTests
{
    private static AudioFile Song()
    {
        var f = new AudioFile(@"C:\Music\Hidden Orchestra\2010 - Night Walks\03 - Antiphon.mp3");
        f.Fields.Set("ARTIST", "Hidden Orchestra");
        f.Fields.Set("ALBUM", "Night Walks");
        f.Fields.Set("TITLE", "Antiphon");
        f.Fields.Set("TRACK", "3/9");
        f.Fields.Set("YEAR", "2010");
        f.Fields.Set("GENRE", ["Jazz", "Electronic"]);
        f.Info = new AudioInfo { Duration = TimeSpan.FromSeconds(372), Bitrate = 320, SampleRate = 44100 };
        f.Size = 14_000_000;
        return f;
    }

    private static string Run(string script) => Script.Run(script, new ScriptContext(Song()));

    [Theory]
    [InlineData("%artist% - %title%", "Hidden Orchestra - Antiphon")]
    [InlineData("$num(%track%,2). %title%", "03. Antiphon")]
    [InlineData("[%discnumber%-]%track%", "3/9")]
    [InlineData("[CD$num(%discnumber%,1)\\]%title%", "Antiphon")]
    [InlineData("'%artist%' is raw", "%artist% is raw")]
    [InlineData("it''s", "it's")]
    [InlineData("%genre%", "Jazz\\\\Electronic")]
    [InlineData("$meta(genre)", "Jazz, Electronic")]
    [InlineData("$meta(genre,1)", "Electronic")]
    [InlineData("$meta_sep(genre, / )", "Jazz / Electronic")]
    [InlineData("$upper(%title%)", "ANTIPHON")]
    [InlineData("$lower(%title%)", "antiphon")]
    [InlineData("$caps(the dark SIDE of the moon)", "The Dark Side Of The Moon")]
    [InlineData("$caps2(the dark SIDE)", "The Dark SIDE")]
    [InlineData("$caps3(the DARK side)", "The dark side")]
    [InlineData("$left(%title%,4)", "Anti")]
    [InlineData("$right(%title%,4)", "phon")]
    [InlineData("$mid(%title%,2,3)", "nti")]
    [InlineData("$len(%title%)", "8")]
    [InlineData("$cutLeft(%title%,4)", "phon")]
    [InlineData("$cutRight(%title%,4)", "Anti")]
    [InlineData("$replace(%title%,phon,dote,Anti,Ante)", "Antedote")]
    [InlineData("$regexp(%artist%,^(\\w+) (\\w+)$,$2 $1)", "Orchestra Hidden")]
    [InlineData("$regexp(abc,B,x)", "axc")]
    [InlineData("$regexp(abc,B,x,0)", "abc")]
    [InlineData("$if($eql(%year%,2010),old,new)", "old")]
    [InlineData("$if(%comment%,has,none)", "none")]
    [InlineData("$if2(%comment%,fallback)", "fallback")]
    [InlineData("$ifgreater(%_bitrate%,256,high,low)", "high")]
    [InlineData("$iflonger(%title%,5,long,short)", "long")]
    [InlineData("$add(1,2,3)", "6")]
    [InlineData("$sub(10,3)", "7")]
    [InlineData("$mul(4,5)", "20")]
    [InlineData("$div(9,2)", "4")]
    [InlineData("$mod(9,2)", "1")]
    [InlineData("$and($eql(a,A),$neql(a,b))", "1")]
    [InlineData("$or($eql(a,b),$not($eql(a,b)))", "1")]
    [InlineData("$grtr(10,9)", "1")]
    [InlineData("$less(10,9)", "0")]
    [InlineData("$isdigit(123)", "1")]
    [InlineData("$odd(3)", "1")]
    [InlineData("$strchr(Antiphon,p)", "5")]
    [InlineData("$strrchr(banana,a)", "6")]
    [InlineData("$strstr(banana,na)", "3")]
    [InlineData("$strrstr(banana,na)", "5")]
    [InlineData("$trim(  x  )", "x")]
    [InlineData("$trim(--x--,-)", "x")]
    [InlineData("$validate(AC/DC: Live?,-)", "AC-DC- Live-")]
    [InlineData("$reverse(abc)", "cba")]
    [InlineData("$repeat(ab,3)", "ababab")]
    [InlineData("$char(65)", "A")]
    [InlineData("$ord(A)", "65")]
    [InlineData("$sort(b; c; a,; )", "a; b; c")]
    [InlineData("$dedup(a; b; a,; )", "a; b")]
    [InlineData("$distance(kitten,sitting)", "3")]
    [InlineData("$folderdepth(C:\\a\\b\\c)", "4")]
    [InlineData("$fmtDuration(372)", "6:12")]
    [InlineData("$fmtDuration(372,s,1)", "0:06:12")]
    [InlineData("%_length%", "6:12")]
    [InlineData("%_length_seconds%", "372")]
    [InlineData("%_filename%", "03 - Antiphon")]
    [InlineData("%_filename_ext%", "03 - Antiphon.mp3")]
    [InlineData("%_extension%", "mp3")]
    [InlineData("%_directory%", "2010 - Night Walks")]
    [InlineData("%_parent_directory%", "Hidden Orchestra")]
    [InlineData("%_folderpath%", "C:\\Music\\Hidden Orchestra\\2010 - Night Walks\\")]
    [InlineData("$put(x,5)$get(x)", "55")]
    [InlineData("$puts(x,5)$get(x)", "5")]
    [InlineData("$if3(%comment%,%album%,none)", "Night Walks")]
    [InlineData("100% sure", "100% sure")]
    [InlineData("$notafunction", "$notafunction")]
    public void Evaluates(string script, string expected) => Assert.Equal(expected, Run(script));

    [Fact]
    public void Brackets_hide_when_nothing_inside_has_a_value()
    {
        Assert.Equal("Antiphon", Run("[%comment% - ]%title%"));
        Assert.Equal("2010 - Antiphon", Run("[%year% - ]%title%"));
        Assert.Equal("Antiphon", Run("[$num(%discnumber%,2).]%title%"));
    }

    [Fact]
    public void Counter_comes_from_the_context()
    {
        var ctx = new ScriptContext(Song()) { Counter = 7 };
        Assert.Equal("007", Script.Run("$num(%_counter%,3)", ctx));
    }

    [Fact]
    public void Matching_pattern_reads_folders_and_skips_dummy()
    {
        var p = new MatchingPattern(@"%artist%\%year% - %album%\%track% - %title%");
        var fields = p.MatchPath(Song().Path)!;
        Assert.Equal("Hidden Orchestra", fields.First("ARTIST"));
        Assert.Equal("2010", fields.First("YEAR"));
        Assert.Equal("Night Walks", fields.First("ALBUM"));
        Assert.Equal("03", fields.First("TRACK"));
        Assert.Equal("Antiphon", fields.First("TITLE"));

        var d = new MatchingPattern("%dummy% - %title%").Match("03 - Antiphon")!;
        Assert.False(d.Contains("DUMMY"));
        Assert.Equal("Antiphon", d.First("TITLE"));
        Assert.Null(new MatchingPattern("%a% _ %b%").Match("nothing here"));
    }
}
