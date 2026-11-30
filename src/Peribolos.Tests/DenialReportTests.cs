namespace Peribolos.Tests;

public class DenialReportTests
{
    static readonly string[] ReadOnly = [@"C:\Program Files\App", @"C:\Users\alice\Documents\App Plugins"];
    static readonly string[] ReadWrite = [@"C:\Users\alice\AppData\Roaming\App"];
    static readonly string[] PathFolders = [@"C:\Tools\bin", ""];

    static DenialReport.Entry Single(params Denial[] denials) =>
        DenialReport.Build(denials, ReadOnly, ReadWrite, PathFolders).Single();

    static Denial File(string resource, string access = "read") => new(resource, "file", access);

    [Test]
    public void Parse_reads_the_captureDenials_format() =>
        Assert.That(DenialReport.Parse("""
            { "denials": [ { "resource": "C:\\x", "resourceType": "file", "accessType": "write", "pid": 1, "filetime": "2" } ], "summary": {} }
            """), Is.EqualTo(new[] { new Denial(@"C:\x", "file", "write") }));

    [Test]
    public void Denied_files_in_one_folder_are_one_candidate()
    {
        var e = Single(File(@"C:\ProgramData\App\a.txt"), File(@"C:\ProgramData\App\b.txt", "write"));
        Assert.Multiple(() =>
        {
            Assert.That(e.Kind, Is.EqualTo(DenialReport.Kind.Ungranted));
            Assert.That(e.Folder, Is.EqualTo(@"C:\ProgramData\App"));
            Assert.That(e.Access, Is.EqualTo(new[] { "read", "write" }));
            Assert.That(e.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_write_inside_a_readonly_grant_is_refused_on_purpose()
    {
        var e = Single(File(@"C:\Users\alice\Documents\App Plugins\x.dll", "write"));
        Assert.Multiple(() =>
        {
            Assert.That(e.Kind, Is.EqualTo(DenialReport.Kind.ReadOnlyGrant));
            Assert.That(e.Folder, Is.EqualTo(@"C:\Users\alice\Documents\App Plugins"));
        });
    }

    [Test]
    public void A_denial_inside_a_readwrite_grant_is_the_grant_not_taking()
    {
        var e = Single(File(@"C:\Users\alice\AppData\Roaming\App", "write"), File(@"C:\Users\alice\AppData\Roaming\App\sub", "write"));
        Assert.Multiple(() =>
        {
            Assert.That(e.Kind, Is.EqualTo(DenialReport.Kind.Granted));
            Assert.That(e.Folder, Is.EqualTo(@"C:\Users\alice\AppData\Roaming\App"));
        });
    }

    [TestCase(@"C:\Tools\bin", TestName = "a PATH folder")]
    [TestCase(@"C:\Tools\bin\app.exe", TestName = "a program looked up on PATH")]
    [TestCase(@"D:\", TestName = "a drive root")]
    [TestCase(@"C:\Users\alice", TestName = "a folder above a grant")]
    [TestCase(@"C:\Users\alice\Music\desktop.ini", TestName = "desktop.ini")]
    public void Probes_every_app_makes_are_noise(string resource) =>
        Assert.That(Single(File(resource)).Kind, Is.EqualTo(DenialReport.Kind.Noise));

    [Test]
    public void Registry_and_capability_denials_are_not_files() =>
        Assert.That(DenialReport.Build([new(@"\REGISTRY\MACHINE\X", "other", "read"), new("smbios", "capability", "unknown")],
            ReadOnly, ReadWrite, PathFolders).Select(e => e.Kind), Is.All.EqualTo(DenialReport.Kind.NotAFile));

    [Test]
    public void Candidates_come_first() =>
        Assert.That(DenialReport.Build([new("smbios", "capability", "unknown"), File(@"D:\"), File(@"C:\ProgramData\App\a.txt")],
            ReadOnly, ReadWrite, PathFolders).First().Kind, Is.EqualTo(DenialReport.Kind.Ungranted));

    [Test]
    public void A_read_denial_inside_a_readonly_grant_is_already_granted()
    {
        var e = Single(File(@"C:\Program Files\App", "read"));
        Assert.Multiple(() =>
        {
            Assert.That(e.Kind, Is.EqualTo(DenialReport.Kind.Granted));
            Assert.That(e.Folder, Is.EqualTo(@"C:\Program Files\App"));
        });
    }

    [Test]
    public void Nested_grants_use_the_most_specific_grant()
    {
        var ro = new[] { @"C:\App", @"C:\Work\Plugins" };
        var rw = new[] { @"C:\App\Data", @"C:\Work" };
        var entries = DenialReport.Build(
            [File(@"C:\App\Data\a.txt", "write"), File(@"C:\Work\Plugins\p.dll", "write")],
            ro, rw, PathFolders);
        Assert.Multiple(() =>
        {
            Assert.That(entries.Single(e => e.Folder == @"C:\App\Data").Kind, Is.EqualTo(DenialReport.Kind.Granted));
            Assert.That(entries.Single(e => e.Folder == @"C:\Work\Plugins").Kind, Is.EqualTo(DenialReport.Kind.ReadOnlyGrant));
        });
    }

    [Test]
    public void Parse_refuses_a_log_missing_the_denials_array() =>
        Assert.That(() => DenialReport.Parse("{}"), Throws.TypeOf<PolicyException>());
}
