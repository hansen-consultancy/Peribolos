using System.Text.Json.Nodes;

namespace Peribolos.Tests;

public class PolicyRendererTests
{
    const string Profile = @"C:\Users\alice";
    const string LocalAppData = Profile + @"\AppData\Local";
    const string Data = LocalAppData + @"\Peribolos\containers\app";
    // Redirected, as OneDrive does: Documents is not %USERPROFILE%\Documents.
    const string Documents = Profile + @"\OneDrive\Documenten";
    const string DotnetRoot = LocalAppData + @"\dotnetup\dotnet";
    static readonly string[] HostOnly = [@"C:\Program Files\Peribolos", LocalAppData + @"\Peribolos"];

    static readonly Dictionary<string, string> Env = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USERPROFILE"] = Profile,
        ["APPDATA"] = Profile + @"\AppData\Roaming",
        ["LOCALAPPDATA"] = LocalAppData,
        ["ProgramFiles"] = @"C:\Program Files",
        ["DOTNET_ROOT"] = DotnetRoot,
    };

    static string Expand(string s) => Expand(s, Env);

    static string Expand(string s, IReadOnlyDictionary<string, string> env)
    {
        foreach (var (k, v) in env) s = s.Replace($"%{k}%", v, StringComparison.OrdinalIgnoreCase);
        return s;
    }

    static RenderedPolicy Render(AppDefinition app, Func<string, bool>? exists = null) =>
        PolicyRenderer.Render(app, Data, Documents, HostOnly, Expand, exists ?? (_ => true));

    static AppDefinition App(string readonlyPaths = "\"{install}\"", string readwritePaths = "\"{data}\\\\Roaming\"", string files = "{}", string profileFiles = "{}") =>
        AppDefinition.Parse($$"""
            {
              "id": "app", "name": "App", "exe": "app.exe", "install": ["%ProgramFiles%\\App"],
              "files": {{files}}, "profileFiles": {{profileFiles}},
              "policy": {
                "containment": "processcontainer",
                "process": { "commandLine": "\"{install}\\app.exe\"", "env": ["APPDATA={data}\\Roaming"] },
                "filesystem": { "readonlyPaths": [{{readonlyPaths}}], "readwritePaths": [{{readwritePaths}}] }
              }
            }
            """, "test");

    static string[] Grants(RenderedPolicy r, string name) =>
        [.. r.Policy["filesystem"]![name]!.AsArray().Select(n => n!.GetValue<string>())];

    static AppDefinition Shipped(string id) =>
        AppDefinition.LoadAll([Path.Combine(AppContext.BaseDirectory, "apps")]).Single(a => a.Id == id);

    [Test]
    public void Tokens_and_variables_resolve_for_this_user()
    {
        var r = Render(App());
        Assert.Multiple(() =>
        {
            Assert.That(r.InstallFolder, Is.EqualTo(@"C:\Program Files\App"));
            Assert.That(r.Policy["process"]!["commandLine"]!.GetValue<string>(), Is.EqualTo("\"C:\\Program Files\\App\\app.exe\""));
            Assert.That(r.Policy["process"]!["env"]![0]!.GetValue<string>(), Is.EqualTo("APPDATA=" + Data + @"\Roaming"));
            Assert.That(Grants(r, "readwritePaths"), Is.EqualTo(new[] { Data + @"\Roaming" }));
        });
    }

    [Test]
    public void The_first_install_folder_that_exists_wins()
    {
        var app = App() with { Install = [@"D:\Missing", "%ProgramFiles%\\App"] };
        Assert.That(Render(app, p => !p.StartsWith(@"D:\")).InstallFolder, Is.EqualTo(@"C:\Program Files\App"));
    }

    [Test]
    public void An_app_that_is_not_installed_is_refused_with_its_name() =>
        Assert.That(() => Render(App(), _ => false), Throws.TypeOf<PolicyException>().With.Message.Contains("App isn't installed"));

    [Test]
    public void A_missing_readonly_folder_is_left_out_and_readwrite_folders_are_created()
    {
        var r = Render(App(readonlyPaths: "\"{install}\", \"%USERPROFILE%\\\\Plugins\"", readwritePaths: "\"%APPDATA%\\\\App\""),
            p => !p.EndsWith("Plugins"));
        Assert.Multiple(() =>
        {
            Assert.That(Grants(r, "readonlyPaths"), Is.EqualTo(new[] { @"C:\Program Files\App" }));
            Assert.That(r.Directories, Does.Contain(Profile + @"\AppData\Roaming\App"));
        });
    }

    [TestCase("\"C:\\\\\"", TestName = "an entire drive root containing Peribolos")]
    [TestCase("\"C:\\\\Program Files\\\\Peribolos\"", TestName = "Peribolos's install folder")]
    [TestCase("\"C:\\\\Program Files\"", TestName = "a folder above Peribolos's install folder")]
    [TestCase("\"%LOCALAPPDATA%\\\\Peribolos\\\\policies\\\\app.json\"", TestName = "a policy file")]
    [TestCase("\"%LOCALAPPDATA%\\\\Peribolos\\\\apps\"", TestName = "user app definitions")]
    [TestCase("\"%LOCALAPPDATA%\\\\Peribolos\\\\containers\\\\other\\\\Roaming\"", TestName = "another app's container folder")]
    [TestCase("\"%LOCALAPPDATA%\\\\Peribolos\\\\shortcuts.txt\"", TestName = "the remembered shortcuts file")]
    [TestCase("\"%LOCALAPPDATA%\\\\Peribolos\"", TestName = "Peribolos's whole state folder")]
    [TestCase("\"%LOCALAPPDATA%\"", TestName = "all of LocalAppData")]
    [TestCase("\"{data}\"", TestName = "the data folder itself, not a subfolder")]
    public void A_grant_reaching_host_only_state_is_refused(string grant) =>
        Assert.That(() => Render(App(readwritePaths: grant)), Throws.TypeOf<PolicyException>());

    [Test]
    public void IsSameOrUnder_handles_drive_roots() =>
        Assert.Multiple(() =>
        {
            Assert.That(PolicyRenderer.IsSameOrUnder(@"D:\DevDrive\compile", @"D:\"), Is.True);
            Assert.That(PolicyRenderer.IsSameOrUnder(@"C:\Program Files\Peribolos", @"C:\"), Is.True);
            Assert.That(PolicyRenderer.IsSameOrUnder(@"D:\x", @"C:\"), Is.False);
        });

    [Test]
    public void CaptureDenials_outputPath_in_host_only_state_is_refused()
    {
        var app = App() with
        {
            Policy = JsonNode.Parse("""
                {
                  "filesystem": { "readonlyPaths": ["{install}"] },
                  "processContainer": { "captureDenials": { "mode": "block", "outputPath": "%LOCALAPPDATA%\\Peribolos\\policies\\denials.json" } }
                }
                """)!.AsObject(),
        };
        Assert.That(() => Render(app), Throws.TypeOf<PolicyException>());
    }

    [Test]
    public void A_readonly_grant_reaching_host_only_state_is_refused_too() =>
        Assert.That(() => Render(App(readonlyPaths: "\"%LOCALAPPDATA%\\\\Peribolos\"")), Throws.TypeOf<PolicyException>());

    [TestCase("\"%NOT_SET%\\\\x\"")]
    [TestCase("\"{home}\\\\x\"")]
    public void An_unresolved_variable_or_token_is_refused(string grant) =>
        Assert.That(() => Render(App(readwritePaths: grant)), Throws.TypeOf<PolicyException>());

    [Test]
    public void A_readonly_grant_naming_an_unset_variable_is_left_out() =>
        Assert.That(Grants(Render(App(readonlyPaths: "\"{install}\", \"%NOT_SET%\\\\x\"")), "readonlyPaths"),
            Is.EqualTo(new[] { @"C:\Program Files\App" }));

    [Test]
    public void An_unknown_token_in_a_readonly_grant_is_still_refused() =>
        Assert.That(() => Render(App(readonlyPaths: "\"{home}\\\\x\"")), Throws.TypeOf<PolicyException>());

    [Test]
    public void Documents_resolves_to_the_redirected_folder() =>
        Assert.That(Grants(Render(App(readwritePaths: "\"{documents}\\\\App\"")), "readwritePaths"),
            Is.EqualTo(new[] { Documents + @"\App" }));

    [TestCase("""{ "..\\escape.txt": "x" }""")]
    [TestCase("""{ "C:\\Windows\\x.txt": "x" }""")]
    [TestCase("""{ ".": "x" }""")]
    public void A_seeded_file_outside_the_data_folder_is_refused(string files) =>
        Assert.That(() => PolicyRenderer.Render(App(files: files), Data + "\\", Documents, HostOnly, Expand, _ => true), Throws.TypeOf<PolicyException>());

    [Test]
    public void Seeded_files_land_under_the_data_folder() =>
        Assert.That(Render(App(files: """{ "Roaming\\NuGet\\NuGet.Config": "<configuration />" }""")).Files.Keys,
            Is.EqualTo(new[] { Data + @"\Roaming\NuGet\NuGet.Config" }));

    [TestCase("Bad Id")]
    [TestCase("../x")]
    public void An_id_that_is_not_a_plain_name_is_refused(string id) =>
        Assert.That(() => AppDefinition.Parse($$"""{ "id": "{{id}}", "name": "x", "exe": "x.exe", "install": ["C:\\x"], "policy": {} }""", "test"),
            Throws.TypeOf<PolicyException>());

    [TestCase(@"..\\evil")]
    [TestCase("App: Pro")]
    [TestCase("..")]
    public void A_display_name_not_safe_for_a_shortcut_is_refused(string name) =>
        Assert.That(() => AppDefinition.Parse($$"""{ "id": "app", "name": "{{name}}", "exe": "x.exe", "install": ["C:\\x"], "policy": {} }""", "test"),
            Throws.TypeOf<PolicyException>());

    [TestCase("""{ "id": "app", "name": "App", "exe": "x.exe", "install": [null], "policy": {} }""")]
    [TestCase("""{ "id": "app", "name": "App", "exe": "x.exe", "install": ["C:\\x"], "files": { "a": null }, "policy": {} }""")]
    [TestCase("""{ "id": "app", "name": "App", "exe": "x.exe", "install": ["C:\\x"], "profileFiles": "bad", "policy": {} }""")]
    public void Malformed_definition_entries_throw_PolicyException(string json) =>
        Assert.That(() => AppDefinition.Parse(json, "test"), Throws.TypeOf<PolicyException>());

    [Test]
    public void A_later_folder_replaces_a_definition_with_the_same_id()
    {
        var root = Path.Combine(Path.GetTempPath(), "peribolos-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            string Write(string folder, string name)
            {
                var dir = Directory.CreateDirectory(Path.Combine(root, folder)).FullName;
                File.WriteAllText(Path.Combine(dir, "app.json"), $$"""{ "id": "app", "name": "{{name}}", "exe": "x.exe", "install": ["C:\\x"], "policy": {} }""");
                return dir;
            }
            var apps = AppDefinition.LoadAll([Write("shipped", "Shipped"), Write("user", "Mine"), Path.Combine(root, "missing")]);
            Assert.That(apps.Single().Name, Is.EqualTo("Mine"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Test]
    public void An_invalid_definition_is_skipped_and_reported_without_hiding_the_others()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "peribolos-tests-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "good.json"), """{ "id": "good", "name": "Good", "exe": "x.exe", "install": ["C:\\x"], "policy": {} }""");
            File.WriteAllText(Path.Combine(root, "broken.json"), "{ not json");
            File.WriteAllText(Path.Combine(root, "bad.json"), """{ "id": "Bad Id", "name": "x", "exe": "x.exe", "install": ["C:\\x"], "policy": {} }""");
            File.WriteAllText(Path.Combine(root, "null-install.json"), """{ "id": "nulls", "name": "Nulls", "exe": "x.exe", "install": [null], "policy": {} }""");
            var problems = new List<string>();
            var apps = AppDefinition.LoadAll([root], problems);
            Assert.Multiple(() =>
            {
                Assert.That(apps.Select(a => a.Id), Is.EqualTo(new[] { "good" }));
                Assert.That(problems, Has.Count.EqualTo(3));
                Assert.That(problems, Has.Some.Contains("broken.json").And.Some.Contains("bad.json").And.Some.Contains("null-install.json"));
                Assert.That(() => AppDefinition.LoadAll([root]), Throws.Exception, "without a problems list it still throws");
            });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Test]
    public void Every_shipped_definition_renders()
    {
        var apps = AppDefinition.LoadAll([Path.Combine(AppContext.BaseDirectory, "apps")]);
        Assert.That(apps, Is.Not.Empty);
        foreach (var app in apps)
            Assert.That(() => Render(app), Throws.Nothing, app.Id);
    }

    // The LINQPad 9 policy's promises (README, "LINQPad 9").

    [Test]
    public void LINQPad_gets_its_own_settings_and_queries_and_a_container_only_NuGet()
    {
        var r = Render(Shipped("linqpad9"));
        var env = r.Policy["process"]!["env"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(Grants(r, "readwritePaths"), Is.SupersetOf(new[]
            {
                Profile + @"\AppData\Roaming\LINQPad",
                Documents + @"\LINQPad Queries",
            }));
            Assert.That(env, Is.SupersetOf(new[]
            {
                "APPDATA=" + Data + @"\Roaming",
                "NUGET_PACKAGES=" + Data + @"\nuget-packages",
                "NUGET_HTTP_CACHE_PATH=" + Data + @"\Local\NuGet\v3-cache",
                "NUGET_PLUGINS_CACHE_PATH=" + Data + @"\Local\NuGet\plugins-cache",
            }));
            var config = r.Files[Data + @"\Roaming\NuGet\NuGet.Config"];
            Assert.That(config, Does.Contain("<clear />").And.Contain("https://api.nuget.org/v3/index.json"));
            Assert.That(config.Split("<add ").Length - 1, Is.EqualTo(1), "nuget.org is the only source");
        });
    }

    [TestCase(Profile + @"\.nuget\packages", TestName = "the shared NuGet packages folder (a plugin could plant packages your builds use)")]
    [TestCase(@"C:\ProgramData\LINQPad", TestName = "LINQPad's update cache (uncontained LINQPad installs from it)")]
    [TestCase(Profile + @"\AppData\Roaming\NuGet", TestName = "the real NuGet.Config (private feed credentials)")]
    [TestCase(@"D:\", TestName = "a Dev Drive or any other drive")]
    public void LINQPad_never_gets(string folder)
    {
        var r = Render(Shipped("linqpad9"));
        var grants = Grants(r, "readonlyPaths").Concat(Grants(r, "readwritePaths"));
        Assert.That(grants.Where(g => PolicyRenderer.IsSameOrUnder(g, folder) || PolicyRenderer.IsSameOrUnder(folder, g)), Is.Empty);
    }

    [TestCase("LINQPad Plugins")]
    [TestCase("LINQPad Snippets")]
    public void LINQPad_code_folders_are_readonly_so_a_contained_copy_cannot_plant_code(string folder)
    {
        var r = Render(Shipped("linqpad9"));
        var path = Documents + @"\" + folder;
        Assert.Multiple(() =>
        {
            Assert.That(Grants(r, "readonlyPaths"), Does.Contain(path));
            Assert.That(Grants(r, "readwritePaths"), Does.Not.Contain(path));
        });
    }

    [Test]
    public void LINQPad_reads_a_per_user_dotnet_when_DOTNET_ROOT_points_at_one() =>
        Assert.That(Grants(Render(Shipped("linqpad9")), "readonlyPaths"), Does.Contain(DotnetRoot));

    [Test]
    public void LINQPad_renders_without_DOTNET_ROOT()
    {
        var env = Env.Where(e => e.Key != "DOTNET_ROOT").ToDictionary(StringComparer.OrdinalIgnoreCase);
        var r = PolicyRenderer.Render(Shipped("linqpad9"), Data, Documents, HostOnly, s => Expand(s, env), _ => true);
        Assert.That(Grants(r, "readonlyPaths"), Has.None.Contains("%"));
    }

    // Inside an AppContainer the temp folder is %LOCALAPPDATA%\Packages\<container>\AC\Temp, read from
    // the environment; it exists under the real LocalAppData only, so redirecting it breaks startup.
    [Test]
    public void LINQPad_keeps_the_real_LOCALAPPDATA_and_TEMP() =>
        Assert.That(Render(Shipped("linqpad9")).Policy["process"]!["env"]!.AsArray().Select(n => n!.GetValue<string>().ToUpperInvariant()),
            Has.None.StartsWith("LOCALAPPDATA=").And.None.StartsWith("TEMP=").And.None.StartsWith("TMP="));

    // LINQPad reads its licence from its LocalAppData, which the container replaces with a new profile
    // every launch. It is licensed only with all three files activation writes copied in: the licence,
    // its cache token and a file in .NET's IsolatedStorage, under folder names generated per user.
    // Nothing else of the real folders is reachable.
    [Test]
    public void LINQPad_gets_a_copy_of_the_licence_and_not_its_real_local_folder()
    {
        var r = Render(Shipped("linqpad9"));
        const string IsolatedStorage = @"IsolatedStorage\*\*\StrongName.rgxnfyjm5b5dnnatdapj0ktcnerr44mm\StrongName.rgxnfyjm5b5dnnatdapj0ktcnerr44mm\Files\LastWindowPosition";
        Assert.Multiple(() =>
        {
            Assert.That(r.ProfileFiles, Is.EqualTo(new Dictionary<string, string>
            {
                [@"LINQPad\license.xml"] = LocalAppData + @"\LINQPad\license.xml",
                [@"LINQPad\CacheToken"] = LocalAppData + @"\LINQPad\CacheToken",
                [IsolatedStorage] = LocalAppData + @"\" + IsolatedStorage,
            }));
            Assert.That(Grants(r, "readonlyPaths").Concat(Grants(r, "readwritePaths")),
                Has.None.Matches<string>(g => PolicyRenderer.IsSameOrUnder(g, LocalAppData + @"\LINQPad")));
            Assert.That(r.Policy["processContainer"]!["capabilities"], Is.Null);
        });
    }

    [TestCase(@"..\\escape.txt")]
    [TestCase(@"C:\\x.txt")]
    [TestCase(@".")]
    public void A_profile_file_outside_the_container_LocalAppData_is_refused(string relative) =>
        Assert.That(() => Render(App(profileFiles: $$"""{ "{{relative}}": "%USERPROFILE%\\x" }""")), Throws.TypeOf<PolicyException>());

    [Test]
    public void Profile_file_wildcards_must_pair_up() =>
        Assert.That(() => Render(App(profileFiles: """{ "Store\\x": "%LOCALAPPDATA%\\Store\\*\\x" }""")), Throws.TypeOf<PolicyException>());

    [Test]
    public void A_wildcard_profile_file_lands_at_the_matched_path()
    {
        var host = new Dictionary<string, string[]>
        {
            [@"C:\L\Store"] = ["ab.cd", "ef.gh"],
            [@"C:\L\Store\ab.cd"] = ["x"],
        };
        Assert.That(ProfileFileMatch.Expand(@"Store\*\*", @"C:\L\Store\*\*", (folder, _) => host.GetValueOrDefault(folder) ?? []),
            Is.EqualTo(new[] { (@"Store\ab.cd\x", @"C:\L\Store\ab.cd\x") }));
    }

    [Test]
    public void Profile_file_wildcards_handle_forward_slashes_drive_roots_and_unc_paths()
    {
        var foldersQueried = new List<string>();
        IEnumerable<string> List(string folder, string _)
        {
            foldersQueried.Add(folder);
            return folder switch
            {
                @"C:\" => ["top"],
                @"\\server\share" => ["sub"],
                _ => [],
            };
        }
        Assert.Multiple(() =>
        {
            Assert.That(ProfileFileMatch.Expand("Store/*/file.txt", @"C:\*\file.txt", List).ToArray(),
                Is.EqualTo(new[] { (@"Store\top\file.txt", @"C:\top\file.txt") }));
            Assert.That(foldersQueried, Does.Contain(@"C:\"));
            Assert.That(ProfileFileMatch.Expand(@"Store\*\file.txt", @"\\server\share\*\file.txt", List).ToArray(),
                Is.EqualTo(new[] { (@"Store\sub\file.txt", @"\\server\share\sub\file.txt") }));
        });
    }

    [Test]
    public void A_profile_file_may_not_copy_host_only_state() =>
        Assert.That(() => Render(App(profileFiles: """{ "x.json": "%LOCALAPPDATA%\\Peribolos\\policies\\app.json" }""")),
            Throws.TypeOf<PolicyException>());

    [Test]
    public void LINQPad_cannot_reach_the_host_loopback_or_accept_connections()
    {
        var ingress = Render(Shipped("linqpad9")).Policy["network"]!["ingress"]!;
        Assert.Multiple(() =>
        {
            Assert.That(ingress["default"]!.GetValue<string>(), Is.EqualTo("deny"));
            Assert.That(ingress["hostLoopback"]!.GetValue<string>(), Is.EqualTo("deny"));
        });
    }

    // Notepad++ (README, "Notepad++"): an offline editor of your Documents.

    [Test]
    public void NotepadPP_edits_Documents_and_its_settings_offline()
    {
        var r = Render(Shipped("notepadpp"));
        Assert.Multiple(() =>
        {
            Assert.That(Grants(r, "readwritePaths"), Is.EquivalentTo(new[] { Profile + @"\AppData\Roaming\Notepad++", Documents }));
            Assert.That(Grants(r, "readonlyPaths"), Is.EqualTo(new[] { @"C:\Program Files\Notepad++" }));
            Assert.That(r.Policy["network"]!["egress"]!["default"]!.GetValue<string>(), Is.EqualTo("deny"));
        });
    }

    [Test]
    public void A_scaffold_parses_and_renders_with_only_its_install_folder_readable()
    {
        var app = AppDefinition.Parse(AppDefinition.Scaffold("tool", "Tool", @"C:\Program Files\Tool\tool.exe"), "scaffold");
        var r = Render(app);
        Assert.Multiple(() =>
        {
            Assert.That(app.Exe, Is.EqualTo("tool.exe"));
            Assert.That(Grants(r, "readonlyPaths"), Is.EqualTo(new[] { @"C:\Program Files\Tool" }));
            Assert.That(Grants(r, "readwritePaths"), Is.Empty);
            Assert.That(r.Policy["processContainer"]!["captureDenials"]!["outputPath"]!.GetValue<string>(), Does.StartWith(Data));
            Assert.That(r.Policy["network"]!["ingress"]!["hostLoopback"]!.GetValue<string>(), Is.EqualTo("deny"));
        });
    }

    [Test]
    public void A_scaffold_refuses_an_id_that_is_not_a_plain_name() =>
        Assert.That(() => AppDefinition.Scaffold("My Tool", "x", @"C:\x.exe"), Throws.TypeOf<PolicyException>());

    [Test]
    public void Rendering_leaves_the_definition_untouched()
    {
        var app = App();
        var before = app.Policy.ToJsonString();
        Render(app);
        Assert.That(app.Policy.ToJsonString(), Is.EqualTo(before));
    }

    [Test]
    public void Find_matches_id_name_shortcut_name_and_program()
    {
        var apps = new[] { App() };
        Assert.Multiple(() =>
        {
            foreach (var name in new[] { "app", "APP", "App (contained)", "app.exe" })
                Assert.That(AppDefinition.Find(apps, name), Is.Not.Null, name);
            Assert.That(AppDefinition.Find(apps, "other"), Is.Null);
            Assert.That(AppDefinition.Find(apps, null), Is.Null);
        });
    }

    [Test]
    public void Non_string_policy_values_survive()
    {
        var app = App() with { Policy = JsonNode.Parse("""{ "process": { "timeout": 0, "inheritDefaultEnv": true } }""")!.AsObject() };
        var p = Render(app).Policy["process"]!;
        Assert.Multiple(() =>
        {
            Assert.That(p["timeout"]!.GetValue<int>(), Is.EqualTo(0));
            Assert.That(p["inheritDefaultEnv"]!.GetValue<bool>(), Is.True);
        });
    }
}
