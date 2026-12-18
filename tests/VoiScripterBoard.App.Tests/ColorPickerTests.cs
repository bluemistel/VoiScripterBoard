using System.Windows.Media;
using VoiScripterBoard.App.Views;

namespace VoiScripterBoard.App.Tests;

/// <summary>色を選ぶダイアログの HSV と RGB の変換。</summary>
public class ColorPickerTests
{
    [Theory]
    [InlineData(255, 210, 87)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(43, 43, 43)]
    [InlineData(211, 57, 73)]
    [InlineData(0, 167, 196)]
    public void Hsv_round_trip_keeps_the_color(byte r, byte g, byte b)
    {
        var c = Color.FromRgb(r, g, b);
        var (h, s, v) = ColorPickerDialog.ToHsv(c);
        Assert.Equal(c, ColorPickerDialog.FromHsv(h, s, v));
    }

    [Fact]
    public void Primary_hues()
    {
        Assert.Equal(Colors.Red, ColorPickerDialog.FromHsv(0, 1, 1));
        Assert.Equal(Color.FromRgb(0, 255, 0), ColorPickerDialog.FromHsv(120, 1, 1));
        Assert.Equal(Colors.Blue, ColorPickerDialog.FromHsv(240, 1, 1));
        Assert.Equal(Colors.Red, ColorPickerDialog.FromHsv(360, 1, 1));
        Assert.Equal("#FFD257", ColorPickerDialog.Hex(Color.FromRgb(255, 210, 87)));
    }
}
