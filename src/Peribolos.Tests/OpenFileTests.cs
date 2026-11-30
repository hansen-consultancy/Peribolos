namespace Peribolos.Tests;

public class OpenFileTests
{
    const string File = @"C:\Users\alice\Downloads\notes.txt";
    static readonly string[] HostOnly = [@"C:\Users\alice\AppData\Local\Peribolos"];

    static AppDefinition App(string openFiles = "") => AppDefinition.Parse($$"""
        {
          "id": "app", "name": "App", "exe": "app.exe", "install": ["C:\\App"], {{openFiles}}
          "policy": {
            "process": { "commandLine": "\"{install}\\app.exe\"" },
            "filesystem": { "readonlyPaths": ["{install}"], "readwritePaths": ["{data}\\x"] }
          }
        }
        """, "test");

    // The file doesn't exist as a folder: a folder check must not drop it, nor create it.
    static RenderedPolicy Render(AppDefinition app, params string[] open) =>
        PolicyRenderer.Render(app, @"C:\data\app", @"C:\Users\alice\Documents", HostOnly, s => s, d => d == @"C:\App", open);

    static string[] Grants(RenderedPolicy r, string name) =>
        [.. r.Policy["filesystem"]![name]!.AsArray().Select(n => n!.GetValue<string>())];

    [Test]
    public void An_opened_file_is_granted_read_only_and_passed_to_the_app()
    {
        var r = Render(App(), File);
        Assert.Multiple(() =>
        {
            Assert.That(Grants(r, "readonlyPaths"), Does.Contain(File));
            Assert.That(Grants(r, "readwritePaths"), Does.Not.Contain(File));
            Assert.That(r.Directories, Does.Not.Contain(File));
            Assert.That(r.Policy["process"]!["commandLine"]!.GetValue<string>(), Is.EqualTo($"\"C:\\App\\app.exe\" \"{File}\""));
        });
    }

    [Test]
    public void An_editor_may_write_the_file_it_opened() =>
        Assert.That(Grants(Render(App("\"openFiles\": \"readwrite\","), File), "readwritePaths"), Does.Contain(File));

    [Test]
    public void Without_a_file_the_command_line_is_unchanged() =>
        Assert.That(Render(App()).Policy["process"]!["commandLine"]!.GetValue<string>(), Is.EqualTo("\"C:\\App\\app.exe\""));

    [Test]
    public void Peribolos_own_state_cannot_be_opened() =>
        Assert.That(() => Render(App("\"openFiles\": \"readwrite\","), HostOnly[0] + @"\policies\app.json"), Throws.TypeOf<PolicyException>());

    [Test]
    public void OpenFiles_is_read_or_readwrite() =>
        Assert.That(() => App("\"openFiles\": \"write\","), Throws.TypeOf<PolicyException>());

    [Test]
    public void Notepadpp_may_save_the_file_it_opened() =>
        Assert.That(AppDefinition.LoadAll([Path.Combine(AppContext.BaseDirectory, "apps")]).Single(a => a.Id == "notepadpp").OpenFilesWritable);
}
