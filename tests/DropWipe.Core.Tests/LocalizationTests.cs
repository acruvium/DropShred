using System.Globalization;
using System.Windows.Forms;
using DropWipe.App;
using DropWipe.App.Views;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;
using Xunit;

namespace DropWipe.Core.Tests;

[Collection("Localization")]
public class LocalizationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppLanguage _originalPreference;

    public LocalizationTests()
    {
        _originalPreference = AppLocalizer.Preference;
        _tempDir = Path.Combine(Path.GetTempPath(), "DropWipeLocTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        AppLocalizer.SetLanguage(_originalPreference);
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Theory]
    [InlineData("ko-KR", AppLanguage.Korean)]
    [InlineData("en-US", AppLanguage.English)]
    [InlineData("zh-CN", AppLanguage.ChineseSimplified)]
    [InlineData("zh-Hans-CN", AppLanguage.ChineseSimplified)]
    [InlineData("zh-TW", AppLanguage.ChineseTraditional)]
    [InlineData("zh-HK", AppLanguage.ChineseTraditional)]
    [InlineData("zh-Hant", AppLanguage.ChineseTraditional)]
    [InlineData("ja-JP", AppLanguage.Japanese)]
    [InlineData("de-DE", AppLanguage.German)]
    [InlineData("fr-FR", AppLanguage.English)]
    public void Resolve_MapsSystemUiCultureAccurately(string cultureName, AppLanguage expected)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        Assert.Equal(expected, AppLocalizer.Resolve(AppLanguage.System, culture));
    }

    [Fact]
    public void AllSixLanguages_ProvideLocalizedAlgorithmsAndFailureMessages()
    {
        AppLanguage[] langs =
        [
            AppLanguage.Korean,
            AppLanguage.English,
            AppLanguage.ChineseSimplified,
            AppLanguage.ChineseTraditional,
            AppLanguage.Japanese,
            AppLanguage.German
        ];

        var rand1v = AlgorithmCatalog.GetById("rand1v");
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var lang in langs)
        {
            AppLocalizer.SetLanguage(lang);
            string algName = rand1v.LocalizedDisplayName;
            string errMsg = FailureReasonMessages.ToUserMessage(FailureReason.InUse);
            string volLabel = AppLocalizer.GetDefaultVolumeLabel();

            Assert.False(string.IsNullOrWhiteSpace(algName));
            Assert.False(string.IsNullOrWhiteSpace(errMsg));
            Assert.False(string.IsNullOrWhiteSpace(volLabel));
            names.Add(algName);
        }

        // All 6 languages should produce distinct localized titles for rand1v
        Assert.Equal(6, names.Count);
    }

    [Fact]
    public void SettingsView_LanguageSelector_UpdatesUiAndPersistsPreference()
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                var store = new SettingsStore(_tempDir);
                var settings = new AppSettings { Language = AppLanguage.Korean };
                AppLocalizer.SetLanguage(AppLanguage.Korean);

                using var view = new SettingsView(settings, store) { Size = new System.Drawing.Size(308, 420) };
                var langCombo = FindCombo(view, c => c.Items.Count == 7 && c.Items.Contains("Deutsch"));
                Assert.NotNull(langCombo);

                // Switch to German
                langCombo!.SelectedIndex = (int)AppLanguage.German;
                Assert.Equal(AppLanguage.German, settings.Language);
                Assert.Equal(AppLanguage.German, AppLocalizer.Current);
                Assert.Equal(AppLanguage.German, store.Load().Language);
                Assert.Contains("Einstellungen", FindTitle(view));

                // Switch to Japanese
                langCombo.SelectedIndex = (int)AppLanguage.Japanese;
                Assert.Equal(AppLanguage.Japanese, AppLocalizer.Current);
                Assert.Contains("設定", FindTitle(view));

                // Switch to Chinese Traditional
                langCombo.SelectedIndex = (int)AppLanguage.ChineseTraditional;
                Assert.Equal(AppLanguage.ChineseTraditional, AppLocalizer.Current);
                Assert.Contains("設定", FindTitle(view));

                // Switch to Chinese Simplified
                langCombo.SelectedIndex = (int)AppLanguage.ChineseSimplified;
                Assert.Equal(AppLanguage.ChineseSimplified, AppLocalizer.Current);
                Assert.Contains("设置", FindTitle(view));

                // Switch to English
                langCombo.SelectedIndex = (int)AppLanguage.English;
                Assert.Equal(AppLanguage.English, AppLocalizer.Current);
                Assert.Contains("Settings", FindTitle(view));
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    private static ComboBox? FindCombo(Control root, Func<ComboBox, bool> predicate)
    {
        foreach (Control c in root.Controls)
        {
            if (c is ComboBox cb && predicate(cb))
                return cb;
            var nested = FindCombo(c, predicate);
            if (nested is not null)
                return nested;
        }
        return null;
    }

    private static string FindTitle(Control root)
    {
        var texts = new List<string>();
        foreach (Control c in root.Controls)
        {
            if (c is Label l && !string.IsNullOrEmpty(l.Text))
                texts.Add(l.Text);
            if (c.HasChildren)
                texts.Add(FindTitle(c));
        }
        return string.Join(" | ", texts);
    }
}
