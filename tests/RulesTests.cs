using Jellyfin.Plugin.SettingsManager;
using Xunit;

public class RulesTests
{
    private static Rule Default(string v) => new() { Value = v };

    private static Rule Locked(string v) => new() { Value = v, Locked = true };

    [Fact]
    public void DefaultIsSetOnceAndTheUserMayChangeIt()
    {
        var (value, mark) = Rules.Decide(Default("b"), "a", null);
        Assert.Equal(("b", new Mark("a", "b")), (value, mark));
        Assert.Equal("c", Rules.Decide(Default("b"), "c", mark).Value);
    }

    [Fact]
    public void ANewDefaultReachesOnlyUsersWhoKeptTheOldOne()
    {
        var mark = new Mark("a", "b");
        Assert.Equal("d", Rules.Decide(Default("d"), "b", mark).Value);
        Assert.Equal("c", Rules.Decide(Default("d"), "c", mark).Value);
    }

    [Fact]
    public void LockedIsPutBack() => Assert.Equal(("b", new Mark("a", "b")), Rules.Decide(Locked("b"), "c", new Mark("a", "b")));

    [Fact]
    public void WithoutARuleTheOldValueComesBackUnlessTheUserChangedIt()
    {
        Assert.Equal(("a", null), Rules.Decide(null, "b", new Mark("a", "b")));
        Assert.Equal((null, null), Rules.Decide(null, "b", new Mark(null, "b")));
        Assert.Equal(("c", null), Rules.Decide(null, "c", new Mark("a", "b")));
        Assert.Equal(("c", null), Rules.Decide(null, "c", null));
    }

    [Fact]
    public void SettingsRefuseValuesThatDoNotFit()
    {
        using var json = typeof(RulesTests).Assembly.GetManifestResourceStream("settings.json")!;
        var all = Rules.Load(json).ToDictionary(s => s.Id);
        Assert.True(all["device:alwaysBurnInSubtitleWhenTranscoding"].Accepts("false"));
        Assert.False(all["device:alwaysBurnInSubtitleWhenTranscoding"].Accepts("no"));
        Assert.False(all["config:SubtitleMode"].Accepts("Sometimes"));
        Assert.True(all["look:verticalPosition"].Accepts("-3"));
        Assert.False(all["look:verticalPosition"].Accepts("17"));
        Assert.False(all["look:textColor"].Accepts("red;}"));
    }
}
