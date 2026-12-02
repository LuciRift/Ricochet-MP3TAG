using Ricochet.Mp3Tag.Core;
using Ricochet.Mp3Tag.Core.Actions;
using Ricochet.Mp3Tag.Core.Converters;
using Ricochet.Mp3Tag.Core.Export;
using Ricochet.Mp3Tag.Core.Filtering;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Playlists;
using Ricochet.Mp3Tag.Core.Tags;

namespace Ricochet.Mp3Tag.Tests;

public class FilterTests
{
    private static AudioFile F(string artist, string title, int bitrate, string? album = null)
    {
        var f = new AudioFile($@"C:\m\{artist} - {title}.mp3");
        f.Fields.Set("ARTIST", artist);
        f.Fields.Set("TITLE", title);
        if (album is not null) f.Fields.Set("ALBUM", album);
        f.Info = new AudioInfo { Bitrate = bitrate, Duration = TimeSpan.FromMinutes(5) };
        return f;
    }

    private static readonly AudioFile[] Files =
    [
        F("Hidden Orchestra", "Antiphon", 320, "Night Walks"),
        F("Bonobo", "Kerala", 192),
        F("Hidden Orchestra", "Flight", 128, "Archipelago"),
    ];

    private static int Count(string expr) => Files.Count(FilterExpression.Parse(expr).Matches);

    [Theory]
    [InlineData("", 3)]
    [InlineData("hidden orchestra", 2)]
    [InlineData("artist HAS orchestra", 2)]
    [InlineData("artist IS \"Hidden Orchestra\"", 2)]
    [InlineData("artist IS hidden", 0)]
    [InlineData("\"%_bitrate%\" GREATER 180", 2)]
    [InlineData("\"%_bitrate%\" LESS 180", 1)]
    [InlineData("\"%_bitrate%\" EQUAL 192", 1)]
    [InlineData("album MISSING", 1)]
    [InlineData("album ABSENT", 1)]
    [InlineData("album PRESENT", 2)]
    [InlineData("title MATCHES ^[AK]", 2)]
    [InlineData("artist HAS bonobo OR title IS flight", 2)]
    [InlineData("artist HAS hidden AND NOT title IS flight", 1)]
    [InlineData("NOT (artist HAS hidden)", 1)]
    [InlineData("* HAS kerala", 1)]
    public void Filters(string expression, int expected) => Assert.Equal(expected, Count(expression));
}

public class ConverterTests
{
    private static (Session Session, AudioFile File) Loaded(string ext = "mp3", string name = "Artist - Title")
    {
        var path = Fixtures.Copy(ext, name);
        var session = new Session(new TagOptions());
        var file = session.Engine.Read(path);
        session.WorkingDirectory = file.Directory;
        return (session, file);
    }

    [Fact]
    public void Filename_to_tag_then_tag_to_filename_round_trips()
    {
        var (session, file) = Loaded(name: "Bonobo - Kerala");
        Converter.ApplyFilenameToTag(session, [file], "%artist% - %title%");
        Assert.Equal("Bonobo", session.Engine.Read(file.Path).Fields.First("ARTIST"));
        Assert.Equal("Kerala", file.Fields.First("TITLE"));

        file.Fields.Set("TRACK", "4");
        session.Engine.Write(file);
        Converter.ApplyTagToFilename(session, [file], @"%artist%\$num(%track%,2) %title%");
        Assert.EndsWith(@"Bonobo\04 Kerala.mp3", file.Path);
        Assert.True(File.Exists(file.Path));

        session.UndoLast();
        Assert.EndsWith("Bonobo - Kerala.mp3", file.Path);
        Assert.True(File.Exists(file.Path));
    }

    [Fact]
    public void Tag_to_filename_replaces_characters_files_cannot_hold()
    {
        var (session, file) = Loaded();
        file.Fields.Set("ARTIST", "AC/DC");
        file.Fields.Set("TITLE", "What? \"Live\"");
        var target = Converter.TagToFilenameTarget(file, "%artist% - %title%", session.NameRules);
        Assert.Equal("AC-DC - What ''Live''.mp3", Path.GetFileName(target));
    }

    [Fact]
    public void Tag_to_filename_preview_counts_an_unchanged_name_as_fine()
    {
        var (session, file) = Loaded(name: "Bonobo - Kerala");
        file.Fields.Set("ARTIST", "Bonobo");
        file.Fields.Set("TITLE", "Kerala");
        var row = Assert.Single(Converter.PreviewTagToFilename([file], "%artist% - %title%", session.NameRules, session.WorkingDirectory));
        Assert.True(row.Ok);
        Assert.Equal(row.Before, row.After);
    }

    [Fact]
    public void Filename_to_filename_rearranges()
    {
        var (session, file) = Loaded(name: "Kerala - Bonobo");
        Converter.ApplyFilenameToFilename(session, [file], "%title% - %artist%", "%artist% - %title%");
        Assert.Equal("Bonobo - Kerala.mp3", file.FileName);
    }

    [Fact]
    public void Text_file_to_tag_assigns_lines_in_order()
    {
        var (session, a) = Loaded();
        var b = session.Engine.Read(Fixtures.Copy("mp3", "two"));
        var lines = Converter.SplitLines("1. First\r\n\r\n2. Second\r\n");
        Converter.ApplyTextToTag(session, [a, b], lines, "%track%. %title%");
        Assert.Equal("First", a.Fields.First("TITLE"));
        Assert.Equal("2", b.Fields.First("TRACK"));
    }

    [Fact]
    public void Tag_to_tag_formats_a_field()
    {
        var (session, file) = Loaded();
        file.Fields.Set("ARTIST", "Bonobo");
        file.Fields.Set("TITLE", "Kerala");
        Converter.ApplyTagToTag(session, [file], "COMMENT", "%artist%: %title%");
        Assert.Equal("Bonobo: Kerala", session.Engine.Read(file.Path).Fields.First("COMMENT"));
    }

    [Fact]
    public void Auto_numbering_resets_per_folder()
    {
        var files = new[] { @"C:\a\1.mp3", @"C:\a\2.mp3", @"C:\b\1.mp3" }.Select(p => new AudioFile(p)).ToList();
        var plan = Converter.AutoNumber(files, new AutoNumberOptions
        {
            NextDiscOnDirectoryChange = true,
            ResetTrackOnNextDisc = true,
            SaveTotalTracks = true,
            WriteDiscNumber = true,
        });
        Assert.Equal(["01/02", "02/02", "01/01"], plan.Select(p => p.Track));
        Assert.Equal(["1", "1", "2"], plan.Select(p => p.Disc));
    }
}

public class ActionTests
{
    private static (Session, AudioFile) Loaded()
    {
        var session = new Session(new TagOptions());
        var file = session.Engine.Read(Fixtures.Copy("mp3", "some_file_name"));
        return (session, file);
    }

    private static ActionItem A(ActionKind kind, params (string, string)[] p)
    {
        var a = ActionCatalog.Create(kind);
        foreach (var (k, v) in p) a.Params[k] = v;
        return a;
    }

    [Fact]
    public void Replace_case_split_merge_and_remove()
    {
        var (session, file) = Loaded();
        file.Fields.Set("TITLE", "hello_wide_world");
        file.Fields.Set("ARTIST", "a; b; a");
        file.Fields.Set("COMMENT", "junk");
        ActionRunner.Run(session, [file],
        [
            A(ActionKind.Replace, ("field", "TITLE"), ("find", "_"), ("replace", " ")),
            A(ActionKind.CaseConversion, ("field", "TITLE"), ("mode", "Mixed Case")),
            A(ActionKind.SplitField, ("field", "ARTIST"), ("separator", ";")),
            A(ActionKind.RemoveDuplicateFields, ("field", "ARTIST")),
            A(ActionKind.RemoveFields, ("fields", "COMMENT")),
        ], new ActionServices(), "test");

        var again = session.Engine.Read(file.Path);
        Assert.Equal("Hello Wide World", again.Fields.First("TITLE"));
        Assert.Equal(["a", "b"], again.Fields.Get("ARTIST"));
        Assert.False(again.Fields.Contains("COMMENT"));
    }

    [Fact]
    public void Regex_guess_and_format()
    {
        var (session, file) = Loaded();
        file.Fields.Set("TITLE", "Bonobo - Kerala (Remastered 2019)");
        ActionRunner.Run(session, [file],
        [
            A(ActionKind.ReplaceRegex, ("field", "TITLE"), ("regex", @"\s*\(Remastered \d+\)"), ("replace", "")),
            A(ActionKind.GuessValues, ("source", "%title%"), ("pattern", "%artist% - %title%")),
            A(ActionKind.FormatValue, ("field", "COMMENT"), ("format", "$upper(%artist%)")),
        ], new ActionServices(), "test");
        Assert.Equal("Bonobo", file.Fields.First("ARTIST"));
        Assert.Equal("Kerala", file.Fields.First("TITLE"));
        Assert.Equal("BONOBO", file.Fields.First("COMMENT"));
    }

    [Fact]
    public void Filename_actions_rename_the_file()
    {
        var (session, file) = Loaded();
        ActionRunner.Run(session, [file],
        [
            A(ActionKind.Replace, ("field", "_FILENAME"), ("find", "_"), ("replace", " ")),
            A(ActionKind.CaseConversion, ("field", "_FILENAME"), ("mode", "Mixed Case")),
        ], new ActionServices(), "test");
        Assert.Equal("Some File Name.mp3", file.FileName);
        Assert.True(File.Exists(file.Path));
    }

    [Fact]
    public void Cover_import_and_export()
    {
        var (session, file) = Loaded();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        File.WriteAllBytes(Path.Combine(file.Directory, "folder.png"), png);
        var services = new ActionServices();
        ActionRunner.Run(session, [file], [A(ActionKind.ImportCover, ("file", "%_folderpath%folder.*"))], services, "import");
        Assert.Single(session.Engine.Read(file.Path).Covers);

        ActionRunner.Run(session, [file], [A(ActionKind.ExportCover, ("file", "%_folderpath%exported"))], services, "export");
        Assert.True(File.Exists(Path.Combine(file.Directory, "exported.png")));
    }

    [Fact]
    public void Group_names_carry_menus_and_accelerators()
    {
        var g = new ActionGroup { Name = "Covers#&Import folder.jpg" };
        Assert.Equal(["Covers"], g.MenuPath);
        Assert.Equal("Import folder.jpg", g.DisplayName);
        Assert.Equal('I', g.Accelerator);
    }
}

public class ExportAndPlaylistTests
{
    private static List<AudioFile> Album()
    {
        var list = new List<AudioFile>();
        foreach (var (album, track, title) in new[] { ("B", "2", "Two"), ("A", "1", "One"), ("B", "1", "Uno") })
        {
            var f = new AudioFile($@"C:\m\{album}\{track}.mp3");
            f.Fields.Set("ALBUM", album);
            f.Fields.Set("TRACK", track);
            f.Fields.Set("TITLE", title);
            f.Info = new AudioInfo { Duration = TimeSpan.FromSeconds(60) };
            list.Add(f);
        }
        return list;
    }

    [Fact]
    public void Nested_loops_group_and_sort()
    {
        var (text, _) = ExportEngine.Render("$loop(%album%)'['%album%']'\n$loop(%track%)%_counter%.%title%\n$loopend()$loopend()%_total_files%", Album(), @"C:\out\x.txt");
        Assert.Equal("[A]\n1.One\n[B]\n1.Uno\n2.Two\n3", text);
    }

    [Fact]
    public void Loop_limit_removes_duplicates()
    {
        var (text, _) = ExportEngine.Render("$loop(%album%,1)%album%;$loopend()", Album(), @"C:\out\x.txt");
        Assert.Equal("A;B;", text);
    }

    [Fact]
    public void Default_templates_render()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Templates", "Export");
        Assert.True(Directory.Exists(folder));
        foreach (var template in Directory.GetFiles(folder, "*.mte"))
        {
            var (text, _) = ExportEngine.Render(File.ReadAllText(template), Album(), @"C:\out\x.txt");
            Assert.Contains("One", text);
        }
    }

    [Fact]
    public void Playlists_are_written_relative_and_read_back()
    {
        var session = new Session(new TagOptions());
        var a = session.Engine.Read(Fixtures.Copy("mp3", "one"));
        var path = PlaylistWriter.Write(new PlaylistOptions(), [a], Path.Combine(a.Directory, "list.m3u8"));
        var text = File.ReadAllText(path);
        Assert.Contains("#EXTINF:", text);
        Assert.Contains("one.mp3", text);
        Assert.Equal([a.Path], PlaylistReader.Read(path));
    }
}
