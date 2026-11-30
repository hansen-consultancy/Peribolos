namespace Peribolos.Tests;

public class ShortcutsTests
{
    static string[] Reconcile(string[] remembered, string[] known, params string[] withShortcut) =>
        [.. Shortcuts.Reconcile(remembered, known, id => withShortcut.Contains(id)).Order()];

    [Test]
    public void A_shortcut_made_before_the_record_existed_is_adopted() =>
        Assert.That(Reconcile([], ["linqpad9", "notepadpp"], "linqpad9"), Is.EqualTo(new[] { "linqpad9" }));

    [Test]
    public void A_shortcut_the_user_deleted_is_forgotten() =>
        Assert.That(Reconcile(["linqpad9"], ["linqpad9"]), Is.Empty);

    [Test]
    public void An_app_without_a_definition_now_keeps_its_place() =>
        Assert.That(Reconcile(["mine"], ["linqpad9"]), Is.EqualTo(new[] { "mine" }));

    [Test]
    public void Ids_match_whatever_their_case() =>
        Assert.That(Reconcile(["LINQPad9"], ["linqpad9"]), Is.Empty);
}
