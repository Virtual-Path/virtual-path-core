using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class SettingsTests
{
    [Fact]
    public void AppSettings_DefaultFov_IsFortyFiveDegrees()
    {
        Assert.Equal(45f, new AppSettings().DefaultFov);
    }

    [Fact]
    public void AppSettings_ShowRenderStats_IsEnabledByDefault()
    {
        Assert.True(new AppSettings().ShowRenderStats);
    }

    [Fact]
    public void AppSettings_LengthUnit_DefaultsToMillimetres()
    {
        Assert.Equal("mm", new AppSettings().LengthUnit);
    }

    [Fact]
    public void AppSettings_Lens_DefaultsToTelephotoFocalAndEighteenInchSensor()
    {
        var settings = new AppSettings();
        Assert.Equal(6.5f, settings.LensFocalLength);
        Assert.Equal("1/1.8", settings.LensSensor);
    }

    [Theory]
    [InlineData(45f, 45f)]
    [InlineData(20f, 20f)]
    [InlineData(90f, 90f)]
    [InlineData(60f, 60f)]
    [InlineData(5f, 20f)]
    [InlineData(120f, 90f)]
    [InlineData(0f, 45f)]
    [InlineData(-30f, 45f)]
    [InlineData(float.NaN, 45f)]
    public void ClampFov_KeepsValueInSupportedRange(float input, float expected)
    {
        Assert.Equal(expected, SettingsService.ClampFov(input));
    }

    [Fact]
    public void ClampFov_IsBoundedByConstants()
    {
        Assert.Equal(SettingsService.DefaultFovValue, SettingsService.ClampFov(float.NegativeInfinity));
        Assert.Equal(SettingsService.MaxFov, SettingsService.ClampFov(float.PositiveInfinity));
        Assert.Equal(SettingsService.DefaultFovValue, SettingsService.ClampFov(float.NaN));
    }
}
