using System.Text;

namespace EdVektor.Journal.Tests;

public class JournalReaderTests
{
    private const string LoadGame = """{ "timestamp":"2026-11-20T17:00:00Z", "event":"LoadGame", "Commander":"Jameson", "Ship":"Krait_MkII", "Ship_Localised":"Krait Mk II", "GameMode":"Solo", "Credits":1234567 }""";
    private const string Jump = """{ "timestamp":"2026-11-20T17:05:00Z", "event":"FSDJump", "StarSystem":"Sol", "JumpDist":8.125 }""";
    private const string Music = """{ "timestamp":"2026-11-20T17:05:01Z", "event":"Music", "MusicTrack":"Exploration" }""";

    [Fact]
    public void Reads_history_then_only_new_lines()
    {
        using var dir = new TempFolder();
        var file = dir.File("Journal.2026-11-20T170000.01.log");
        File.WriteAllText(file, LoadGame + "\r\n" + Jump + "\r\n");

        var reader = new JournalReader(dir.Path);
        var first = reader.ReadNew();
        Assert.Equal(["LoadGame", "FSDJump"], first.Select(e => e.Event));
        Assert.Empty(reader.ReadNew());

        File.AppendAllText(file, Music + "\r\n");
        var next = Assert.Single(reader.ReadNew());
        Assert.Equal("Music", next.Event);
        Assert.Null(next.Activity);
    }

    [Fact]
    public void Leaves_a_half_written_line_for_the_next_read()
    {
        using var dir = new TempFolder();
        var file = dir.File("Journal.2026-11-20T170000.01.log");
        File.WriteAllText(file, LoadGame + "\n" + Jump[..20]);

        var reader = new JournalReader(dir.Path);
        Assert.Single(reader.ReadNew());

        File.AppendAllText(file, Jump[20..] + "\n");
        Assert.Equal("FSDJump", Assert.Single(reader.ReadNew()).Event);
    }

    [Fact]
    public void Skips_broken_and_blank_lines_and_a_byte_order_mark()
    {
        using var dir = new TempFolder();
        var file = dir.File("Journal.2026-11-20T170000.01.log");
        var text = LoadGame + "\n\n{ not json\n" + """{ "timestamp":"2026-11-20T17:00:00Z" }""" + "\n" + Jump + "\n";
        File.WriteAllBytes(file, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]);

        var entries = new JournalReader(dir.Path).ReadNew();
        Assert.Equal(["LoadGame", "FSDJump"], entries.Select(e => e.Event));
    }

    [Fact]
    public void Follows_into_a_new_file()
    {
        using var dir = new TempFolder();
        File.WriteAllText(dir.File("Journal.2026-11-20T170000.01.log"), LoadGame + "\n");
        var reader = new JournalReader(dir.Path);
        reader.ReadNew();

        File.WriteAllText(dir.File("Journal.2026-11-20T180000.01.log"), Jump + "\n");
        Assert.Equal("FSDJump", Assert.Single(reader.ReadNew()).Event);
    }

    [Fact]
    public void Orders_files_by_the_time_in_their_name_across_both_formats()
    {
        using var dir = new TempFolder();
        File.WriteAllText(dir.File("Journal.2024-01-01T120000.01.log"), Jump + "\n");
        File.WriteAllText(dir.File("Journal.200101120000.01.log"), LoadGame + "\n");
        File.WriteAllText(dir.File("Journal.2024-01-01T120000.02.log"), Music + "\n");

        var names = JournalFiles.List(dir.Path).Select(Path.GetFileName);
        Assert.Equal(["Journal.200101120000.01.log", "Journal.2024-01-01T120000.01.log", "Journal.2024-01-01T120000.02.log"], names);
    }

    [Fact]
    public void Reads_the_raw_line_back_from_the_file()
    {
        using var dir = new TempFolder();
        File.WriteAllText(dir.File("Journal.2026-11-20T170000.01.log"), LoadGame + "\r\n" + Jump + "\r\n");

        var jump = new JournalReader(dir.Path).ReadNew()[1];
        Assert.Equal(Jump, JournalFiles.ReadLine(jump));
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 17, 5, 0, TimeSpan.Zero), jump.Timestamp);
    }

    [Fact]
    public void Missing_folder_gives_nothing()
    {
        var reader = new JournalReader(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid()));
        Assert.Empty(reader.ReadNew());
    }
}
