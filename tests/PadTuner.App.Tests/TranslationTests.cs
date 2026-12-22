using System.Runtime.CompilerServices;
using System.Xml.Linq;
using PadTuner.App;
using PadTuner.Core;
using PadTuner.Core.Controllers;
using PadTuner.Core.Emulation;
using PadTuner.Core.Mapping;
using PadTuner.Core.Mouse;
using PadTuner.Core.Power;

namespace PadTuner.App.Tests;

/// <summary>Both languages have the same texts, and every option shown in a list has a label.</summary>
public class TranslationTests
{
    private static string ResourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "PadTuner.App", "Resources"));

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(Path.Combine(ResourceFolder(), file)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static readonly Dictionary<string, string> English = Read("Strings.resx");
    private static readonly Dictionary<string, string> German = Read("Strings.de.resx");

    [Fact]
    public void BothLanguagesHaveTheSameKeys()
    {
        Assert.Empty(English.Keys.Except(German.Keys).Order());
        Assert.Empty(German.Keys.Except(English.Keys).Order());
    }

    [Fact]
    public void NoTextIsEmpty()
    {
        Assert.Empty(English.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key));
        Assert.Empty(German.Where(e => string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key));
    }

    [Fact]
    public void PlaceholdersMatchBetweenLanguages()
    {
        static string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        var mismatched = English.Keys.Intersect(German.Keys).Where(k => Holes(English[k]) != Holes(German[k]));
        Assert.Empty(mismatched);
    }

    public static IEnumerable<object[]> ListedEnums() =>
    [
        [typeof(TriggerMode)], [typeof(TriggerPreset)], [typeof(LightbarEffect)], [typeof(ActionKind)], [typeof(MouseAction)],
        [typeof(SpecialAction)], [typeof(StickMode)], [typeof(IdleTimeout)], [typeof(EmulationMode)], [typeof(MicLed)],
        [typeof(LedBrightness)], [typeof(GyroActivation)],
    ];

    /// <summary>Lists show enum values through "{Type}_{Value}" texts; a missing one would show the raw name.</summary>
    [Theory]
    [MemberData(nameof(ListedEnums))]
    public void EveryListedOptionHasALabel(Type type)
    {
        var missing = Enum.GetNames(type).Select(n => $"{type.Name}_{n}").Where(k => !English.ContainsKey(k));
        Assert.Empty(missing);
    }

    /// <summary>"Buttons_Cross_Xbox" replaces "Buttons_Cross" for Xbox controllers; a typo in the name would never be shown.</summary>
    [Fact]
    public void ControllerVariantsBelongToAText()
    {
        var kinds = Enum.GetNames<ControllerKind>().Select(k => "_" + k).ToList();
        var variants = English.Keys.Where(k => kinds.Any(s => k.EndsWith(s, StringComparison.Ordinal))).ToList();
        Assert.NotEmpty(variants);
        Assert.Empty(variants.Where(v => !English.ContainsKey(v[..v.LastIndexOf('_')])));
    }

    [Fact]
    public void ButtonNamesFollowTheConnectedController()
    {
        string Name(ControllerKind kind, string key)
        {
            Loc.Instance.Controller = kind;
            return Loc.Get(key);
        }
        try
        {
            Assert.Equal("A", Name(ControllerKind.Xbox, "Key_Cross"));
            Assert.Equal("B", Name(ControllerKind.Nintendo, "Key_Cross"));
            Assert.Equal("ZL", Name(ControllerKind.Nintendo, "Buttons_L2"));
            Assert.Equal("Share", Name(ControllerKind.DualShock, "Buttons_Create"));
            Assert.Equal("L2", Name(ControllerKind.Steam, "Buttons_L2")); // no variant: the plain text
            Assert.Equal("Create", Name(ControllerKind.DualSense, "Buttons_Create"));
        }
        finally
        {
            Loc.Instance.Controller = ControllerKind.DualSense;
        }
    }

    [Fact]
    public void EveryMappableButtonHasALabel()
    {
        var missing = MappingViewModel.Targets.Append(Buttons.Mute).Select(b => $"Buttons_{b}").Where(k => !English.ContainsKey(k));
        Assert.Empty(missing);
        Assert.Empty(MappingViewModel.Holds.Concat(MappingViewModel.Triggers).Select(e => $"{e.GetType().Name}_{e}").Where(k => !English.ContainsKey(k)));
    }
}
