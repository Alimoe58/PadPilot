using PadTuner.Core.Emulation;

namespace PadTuner.Core.Tests;

/// <summary>Hiding several controllers, against a simulated HidHide.</summary>
public class HidHideTests
{
    private sealed class FakeHidHide
    {
        public HashSet<string> Hidden { get; } = [];
        public HashSet<string> Apps { get; } = [];
        public bool Cloak { get; set; }
        public int Calls { get; private set; }

        public string Run(string[] args)
        {
            Calls++;
            string output = "";
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--dev-hide": Hidden.Add(args[++i]); break;
                    case "--dev-unhide": Hidden.Remove(args[++i]); break;
                    case "--app-reg": Apps.Add(args[++i]); break;
                    case "--cloak-on": Cloak = true; break;
                    case "--cloak-off": Cloak = false; break;
                    case "--cloak-state": output = Cloak ? "--cloak-on\r\n" : "--cloak-off\r\n"; break;
                    case "--dev-list": output = string.Join("\r\n", Hidden.Select(h => $"--dev-hide \"{h}\"")); break;
                    case "--dev-all":
                        output = """[{"devices":[{"symbolicLink":"path1","deviceInstancePath":"ONE"},{"symbolicLink":"path2","deviceInstancePath":"TWO"}]}]""";
                        break;
                    default: throw new InvalidOperationException(args[i]);
                }
            }
            return output;
        }
    }

    [Fact]
    public void HidesAndReleasesControllersOneByOne()
    {
        var driver = new FakeHidHide();
        var hidHide = new HidHideController(run: driver.Run);

        Assert.True(hidHide.Update(["path1"], "app"));
        Assert.True(hidHide.Update(["path1", "path2"], "app"));
        Assert.Equal(["ONE", "TWO"], driver.Hidden.Order());
        Assert.True(driver.Cloak && hidHide.CloakSetByUs && driver.Apps.Contains("app"));

        int calls = driver.Calls;
        Assert.True(hidHide.Update(["path2", "path1"], "app"));
        Assert.Equal(calls, driver.Calls); // nothing to do

        Assert.True(hidHide.Update(["path2"], "app"));
        Assert.Equal(["TWO"], driver.Hidden);
        Assert.True(driver.Cloak); // the other one is still hidden
        Assert.False(hidHide.IsHidden("path1"));
        Assert.True(hidHide.IsHidden("path2"));

        Assert.True(hidHide.Release());
        Assert.Empty(driver.Hidden);
        Assert.False(driver.Cloak);
        Assert.False(hidHide.CloakSetByUs);
    }

    [Fact]
    public void OneUnknownControllerDoesNotStopTheOthers()
    {
        var driver = new FakeHidHide();
        var hidHide = new HidHideController(run: driver.Run);
        Assert.False(hidHide.Update(["XInput#0", "path2"], "app"));
        Assert.NotNull(hidHide.LastError);
        Assert.Equal(["TWO"], driver.Hidden);
    }

    [Fact]
    public void ACrashedRunIsUndoneAndTheUsersOwnSetupIsKept()
    {
        var driver = new FakeHidHide { Cloak = true };
        driver.Hidden.UnionWith(["ONE", "USERS"]);
        var hidHide = new HidHideController(["ONE"], cloakSetByUs: true, driver.Run);
        Assert.True(hidHide.Release());
        Assert.Equal(["USERS"], driver.Hidden);
        Assert.True(driver.Cloak); // the user hides something too
    }
}
