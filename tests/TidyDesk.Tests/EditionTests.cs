using System;
using System.Linq;
using Xunit;

namespace TidyDesk.Tests;

/// <summary>Ücretsiz/Pro ayrımı: neyin kilitlendiği ve neyin hiçbir zaman kilitlenmediği.</summary>
public sealed class EditionTests : IDisposable
{
    public EditionTests() => Strings.SetLanguage("tr");

    public void Dispose() => Edition.Override(null);

    [Fact]
    public void Free_LocksEverythingButLayoutRecovery()
    {
        Edition.Override(false);
        foreach (Feature f in Enum.GetValues(typeof(Feature)))
            Assert.Equal(f == Feature.LayoutRecovery, Edition.Allows(f));
    }

    [Fact]
    public void Pro_AllowsEverything()
    {
        Edition.Override(true);
        Assert.All(Enum.GetValues(typeof(Feature)).Cast<Feature>(), f => Assert.True(Edition.Allows(f)));
    }

    [Fact]
    public void DeveloperBuild_IsProUnlessAskedForFree()
    {
        Edition.Override(null);
        Environment.SetEnvironmentVariable("TIDYDESK_EDITION", "free");
        try
        {
            Assert.False(Edition.IsPro);
            Edition.Override(null);
            Environment.SetEnvironmentVariable("TIDYDESK_EDITION", null);
            Assert.True(Edition.IsPro); // testler paket dışında, geliştirici derlemesiyle çalışır
        }
        finally { Environment.SetEnvironmentVariable("TIDYDESK_EDITION", null); }
    }

    [Fact]
    public void Free_RulesAreKeptButNotApplied()
    {
        var settings = new Settings();
        settings.Rules.Add(TidyRule.Parse("on|all|fatura||Faturalar"));
        Edition.Override(false);
        Assert.Empty(settings.RulesFor(Location.DesktopId));
        Assert.Single(settings.Rules); // ayarlarda duruyor; Pro yeniden alınınca çalışır
        Edition.Override(true);
        Assert.Single(settings.RulesFor(Location.DesktopId));
    }

    [Fact]
    public void Free_CanStillUndoEverywhere()
    {
        var settings = new Settings();
        settings.Folders.Add(new CustomFolder { Id = "f12345678", Path = @"C:\Deneme" });
        Edition.Override(false);

        var tidyable = Program.AllLocations(settings).Select(l => l.Id).ToList();
        var undoable = Program.UndoableLocations(settings).Select(l => l.Id).ToList();

        Assert.Equal(new[] { Location.DesktopId }, tidyable);
        Assert.Contains("f12345678", undoable); // Pro iade edilse bile klasördeki son toplama geri alınabilir
        Assert.Contains(Location.DesktopId, undoable);
    }

    [Fact]
    public void ProTexts_UseTheRightPluralForms()
    {
        Strings.SetLanguage("en");
        Assert.Equal("There is 1 loose file on your desktop right now.", Strings.ProTidyCount(1));
        Assert.Equal("There are 23 loose files on your desktop right now.", Strings.ProTidyCount(23));
        Strings.SetLanguage("ru");
        Assert.Contains("файла", Strings.ProTidyCount(3));
        Assert.Contains("файлов", Strings.ProTidyCount(5));
        Strings.SetLanguage("tr");
    }
}
