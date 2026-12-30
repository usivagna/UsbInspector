using Microsoft.Win32;
using UsbInspector.Core.Models;
using UsbInspector.Core.Services;
using UsbInspector_App.ViewModels;

namespace UsbInspector.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private const string TestRegistry = @"Software\UsbInspector.Tests";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    private AppSettingsStore Store => new(Path.Combine(_folder, "settings.json"));

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(TestRegistry, throwOnMissingSubKey: false);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
        else
        {
            File.Delete(_folder);
        }
    }

    [Fact]
    public void ChoicesSurviveARestart()
    {
        var page = new SettingsViewModel(Store, new StartupEntry("app.exe", TestRegistry)) { KeepRunning = true, ShowNotifications = false, LevelIndex = 2 };
        page.LevelIndex = -1; // the list says this while the page is being built
        page.RememberProblems(new HashSet<string> { "B", "A" });

        AppSettings saved = Store.Load();

        Assert.Equal((true, false, NotificationLevel.Everything), (saved.KeepRunning, saved.ShowNotifications, saved.NotificationLevel));
        Assert.Equal(["A", "B"], saved.KnownProblems);
    }

    [Fact]
    public void AFailureToSaveIsStillShownOnceTheSwitchIsBack()
    {
        File.WriteAllText(_folder, "This file is where the folder should be.");
        var page = new SettingsViewModel(Store, new StartupEntry("app.exe", TestRegistry)) { KeepRunning = true };

        page.KeepRunning = page.KeepRunning; // what the switch does when it goes back

        Assert.True(page is { KeepRunning: false, HasError: true });

        page.StartAtSignIn = true;
        Assert.True(page is { StartAtSignIn: true, HasError: true }); // it also keeps the app running, which still can't be saved
        page.StartAtSignIn = false;
        Assert.False(page.HasError);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"NotificationLevel\":\"Loud\"}")]
    [InlineData("{\"NotificationLevel\":99}")]
    [InlineData("{\"KnownProblems\":null}")]
    public void DamagedSettingsDoNotStopTheApp(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), json);

        Assert.Equal(NotificationLevel.PlugAndUnplug, Store.Load().NotificationLevel);
    }

    [Fact]
    public void StartingAtSignInMeansStayingWhenTheWindowIsClosed()
    {
        const string program = @"C:\Program Files\USB Inspector\UsbInspector.App.exe";
        var page = new SettingsViewModel(Store, new StartupEntry(program, TestRegistry));

        page.StartAtSignIn = true;

        using (RegistryKey run = Registry.CurrentUser.OpenSubKey($@"{TestRegistry}\Run")!)
        {
            Assert.Equal($"\"{program}\" --background", run.GetValue("USB Inspector"));
        }

        Assert.True(page is { StartAtSignIn: true, KeepRunning: true });
        Assert.False(new StartupEntry(@"D:\Another copy\UsbInspector.App.exe", TestRegistry).IsOn);

        page.StartAtSignIn = false;
        Assert.True(page is { StartAtSignIn: false, KeepRunning: true });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void SwitchingItOffInTaskManagerIsNoticed(byte state, bool isBlocked)
    {
        var page = new SettingsViewModel(Store, new StartupEntry("app.exe", TestRegistry)) { StartAtSignIn = true };
        using (RegistryKey approved = Registry.CurrentUser.CreateSubKey($@"{TestRegistry}\Explorer\StartupApproved\Run"))
        {
            approved.SetValue("USB Inspector", new byte[] { state, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        }

        Assert.Equal(isBlocked, page.IsStartupBlocked);
    }
}
