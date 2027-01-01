using System.Collections.Generic;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Utilities;

namespace DTXMania.Test.Config;

public class ConfigDataTests
{
    [Fact]
    public void ConfigData_DefaultValues_ShouldBeValid()
    {
        // Arrange & Act
        var config = new ConfigData();

        // Assert
        Assert.Equal("System", GetLastPathSegment(config.SkinPath));
        Assert.Equal("DTXFiles", GetLastPathSegment(config.SongRoots[0]));
        Assert.Equal(1280, config.ScreenWidth);
        Assert.Equal(720, config.ScreenHeight);
        Assert.False(config.FullScreen);
        Assert.True(config.VSyncWait);
        Assert.NotNull(config.KeyBindings);
        Assert.NotNull(config.UnboundDrumButtons);
        Assert.Equal(100, config.ScrollSpeed);
        Assert.Equal(0, config.InputAdjustMs);
        Assert.False(config.Metronome);
        Assert.Equal(70, config.MetronomeVolume);
        Assert.False(config.RandomSelectFromSubBox);
        Assert.Equal(DrumsLaneDisplayMode.AllOn, config.LaneDisplayMode);
        Assert.Equal(DrumsNoteDisplayStyle.Lanes, config.NoteDisplayStyle);
        Assert.False(config.ShowTabPadNames);
        Assert.True(config.ColorTabNotes);
        Assert.True(config.ShowJudgementLine);
        Assert.False(config.EnableLaneFlush);
        Assert.True(config.ShowCombo);
        Assert.False(config.ShowHitTimingFeedback);
    }

    [Fact]
    public void ConfigData_AutoPlayLanes_ShouldDefaultEmptyAndHaveNoPublicSetter()
    {
        var config = new ConfigData();
        var property = typeof(ConfigData).GetProperty("AutoPlayLanes");

        Assert.NotNull(property);
        Assert.False(property!.CanWrite);
        Assert.Empty(Assert.IsType<HashSet<int>>(property.GetValue(config)));
    }

    [Fact]
    public void Constructor_FailRuleDefaults_PreserveCurrentGameplay()
    {
        var config = new ConfigData();

        Assert.Equal(RiskyRange.Default, config.Risky);
        Assert.Equal(GaugeDamageLevel.Normal, config.DamageLevel);
        Assert.True(config.AutoAddGauge);
    }

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(99, 10)]
    public void RiskyRange_Clamp_ShouldKeepValuesWithinContract(int value, int expected)
    {
        Assert.Equal(expected, RiskyRange.Clamp(value));
    }

    [Theory]
    [InlineData(0, "Off")]
    [InlineData(4, "4")]
    public void RiskyRange_Format_ShouldUseOffForDefault(int value, string expected)
    {
        Assert.Equal(expected, RiskyRange.Format(value));
    }

    [Fact]
    public void DefaultConfig_ShouldContainManagedSongRoot()
    {
        var config = new ConfigData();

        Assert.Equal([AppPaths.GetDefaultSongsPath()], config.SongRoots);
    }

    [Theory]
    [InlineData(640, 480)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void ConfigData_SetResolution_ShouldUpdateCorrectly(int width, int height)
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.ScreenWidth = width;
        config.ScreenHeight = height;

        // Assert
        Assert.Equal(width, config.ScreenWidth);
        Assert.Equal(height, config.ScreenHeight);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfigData_SetFullScreen_ShouldUpdateCorrectly(bool fullScreen)
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.FullScreen = fullScreen;

        // Assert
        Assert.Equal(fullScreen, config.FullScreen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfigData_SetVSyncWait_ShouldUpdateCorrectly(bool vsyncWait)
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.VSyncWait = vsyncWait;

        // Assert
        Assert.Equal(vsyncWait, config.VSyncWait);
    }


    [Fact]
    public void ConfigData_KeyBindings_ShouldBeInitialized()
    {
        // Arrange & Act
        var config = new ConfigData();

        // Assert
        Assert.NotNull(config.KeyBindings);
        Assert.IsType<Dictionary<string, int>>(config.KeyBindings);
    }

    [Fact]
    public void ConfigData_KeyBindings_ShouldAllowAddingEntries()
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.KeyBindings["TestKey"] = 42;

        // Assert
        Assert.True(config.KeyBindings.ContainsKey("TestKey"));
        Assert.Equal(42, config.KeyBindings["TestKey"]);
    }

    [Theory]
    [InlineData("Custom/Skin/", "Custom/DTX/")]
    [InlineData("", "")]
    [InlineData("System/", "DTXFiles/")]
    public void ConfigData_SetPaths_ShouldUpdateCorrectly(string skinPath, string dtxPath)
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.SkinPath = skinPath;
        config.SongRoots[0] = dtxPath;

        // Assert
        Assert.Equal(skinPath, config.SkinPath);
        Assert.Equal(dtxPath, config.SongRoots[0]);
    }

    [Theory]
    [InlineData(true, "System/", "CustomSkin")]
    [InlineData(false, "Skins/", "Default")]
    public void ConfigData_SetSkinSettings_ShouldUpdateCorrectly(bool useBoxDefSkin, string systemSkinRoot, string lastUsedSkin)
    {
        // Arrange
        var config = new ConfigData();

        // Act
        config.UseBoxDefSkin = useBoxDefSkin;
        config.SystemSkinRoot = systemSkinRoot;

        // Assert
        Assert.Equal(useBoxDefSkin, config.UseBoxDefSkin);
        Assert.Equal(systemSkinRoot, config.SystemSkinRoot);
    }

    [Fact]
    public void ConfigData_DefaultSkinSettings_ShouldBeCorrect()
    {
        // Arrange & Act
        var config = new ConfigData();

        // Assert
        Assert.True(config.UseBoxDefSkin);
        Assert.Equal("System", GetLastPathSegment(config.SystemSkinRoot));
    }

    private static string GetLastPathSegment(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, '/', '\\');
        return Path.GetFileName(trimmed);
    }


}
