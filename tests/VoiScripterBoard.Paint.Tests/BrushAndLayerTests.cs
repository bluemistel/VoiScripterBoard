using System.Windows;
using System.Windows.Media;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.Paint.Tests;

public class BrushAndLayerTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    private static long DrawAndMeasure(MyPaintBrush brush)
    {
        using var doc = PaintDocument.CreateBlank(400, 200);
        doc.BeginStroke(brush, 50, 100, 0.7f);
        for (var i = 1; i <= 60; i++) doc.StrokeTo(brush, 50 + i * 5, 100, 0.7f, 0, 0, 0.01);
        doc.EndStroke();
        var px = new byte[400 * 200 * 4];
        doc.ActiveLayer!.Surface.ReadBgra(new Int32Rect(0, 0, 400, 200), px, 400 * 4);
        long sum = 0;
        for (var i = 3; i < px.Length; i += 4) sum += px[i];
        return sum;
    }

    private static void Prepare(MyPaintBrush brush, BrushPreset preset)
    {
        Assert.True(brush.Load(preset.Json));
        brush.SetColor(Colors.Black);
        brush.RadiusPixels = 4;
        brush.IsEraser = false;
    }

    public static TheoryData<string> PresetNames() => [.. BrushLibrary.Load().Select(p => p.Name)];

    /// <summary>どのブラシのあとでも、鉛筆はいつもと同じように描ける（前のブラシの設定が残らない）。</summary>
    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Pencil_draws_the_same_after_any_other_brush(string previous) => RunSta(() =>
    {
        var presets = BrushLibrary.Load();
        var pencil = presets.First(p => p.Name == "鉛筆 2B");

        using var fresh = new MyPaintBrush();
        Prepare(fresh, pencil);
        var expected = DrawAndMeasure(fresh);
        Assert.True(expected > 0);

        using var brush = new MyPaintBrush();
        Prepare(brush, presets.First(p => p.Name == previous));
        DrawAndMeasure(brush);
        Prepare(brush, pencil);
        var actual = DrawAndMeasure(brush);

        // libmypaint のブラシにはランダムな揺らぎがあるので、ぴったりではなく近いことを確かめる
        Assert.InRange(actual, expected * 0.8, expected * 1.25);
    });

    [Theory]
    [InlineData(1.0, 0.6, 1.0)]  // 強く押すと設定した太さ
    [InlineData(0.0, 0.0, 1.0)]  // 強さ 0% なら筆圧に関係なく同じ
    [InlineData(0.0, 1.0, 0.05)] // 強さ 100% で筆圧 0 はほぼ消える（下限で止める）
    public void Pressure_scales_the_radius(double pressure, double strength, double expected)
    {
        Assert.Equal(expected, PressureCurve.Scale(pressure, strength), 3);
    }

    [Fact]
    public void Weaker_pressure_gives_thinner_lines()
    {
        var light = PressureCurve.Scale(0.2, 0.6);
        var mid = PressureCurve.Scale(0.5, 0.6);
        var strong = PressureCurve.Scale(0.9, 0.6);
        Assert.True(light < mid && mid < strong && strong <= 1);
    }

    [Fact]
    public void Clear_all_layers_is_undone_in_one_step() => RunSta(() =>
    {
        using var brush = new MyPaintBrush();
        Prepare(brush, BrushLibrary.Load().First(p => p.Name == "鉛筆 2B"));
        using var doc = PaintDocument.CreateBlank(400, 200);
        doc.BeginStroke(brush, 50, 100, 0.7f);
        for (var i = 1; i <= 30; i++) doc.StrokeTo(brush, 50 + i * 5, 100, 0.7f, 0, 0, 0.01);
        doc.EndStroke();
        doc.AddLayer("色");
        doc.BeginStroke(brush, 50, 150, 0.7f);
        for (var i = 1; i <= 30; i++) doc.StrokeTo(brush, 50 + i * 5, 150, 0.7f, 0, 0, 0.01);
        doc.EndStroke();

        long Alpha(PaintLayer l)
        {
            var px = new byte[400 * 200 * 4];
            l.Surface.ReadBgra(new Int32Rect(0, 0, 400, 200), px, 400 * 4);
            long s = 0;
            for (var i = 3; i < px.Length; i += 4) s += px[i];
            return s;
        }

        var before = doc.Layers.Select(Alpha).ToList();
        Assert.All(before, a => Assert.True(a > 0));

        doc.ClearAllLayers();
        Assert.Equal(2, doc.Layers.Count);
        Assert.All(doc.Layers, l => Assert.Equal(0, Alpha(l)));

        doc.Undo();
        Assert.Equal(before, doc.Layers.Select(Alpha).ToList());
        doc.Redo();
        Assert.All(doc.Layers, l => Assert.Equal(0, Alpha(l)));
    });

    [Fact]
    public void Composite_without_paper_keeps_transparency() => RunSta(() =>
    {
        using var doc = new PaintDocument(4, 2);
        var px = new byte[4 * 2 * 4];
        // 左上だけ不透明な赤
        px[0] = 0; px[1] = 0; px[2] = 255; px[3] = 255;
        doc.AddImageLayer("a", new ImageIo.PixelData(4, 2, px));
        var clear = doc.Composite(paper: false);
        Assert.Equal(255, clear.Pixels[3]);
        Assert.Equal(255, clear.Pixels[2]);
        Assert.Equal(0, clear.Pixels[7]); // 隣は透明のまま
        var white = doc.Composite(paper: true);
        Assert.Equal(255, white.Pixels[7]);
        Assert.Equal(255, white.Pixels[4]);
    });

    [Fact]
    public void Image_layer_can_be_inserted_at_the_bottom() => RunSta(() =>
    {
        using var doc = PaintDocument.CreateBlank(4, 2);
        doc.InsertImageLayer(0, "下絵", new ImageIo.PixelData(4, 2, new byte[4 * 2 * 4]), 0.35);
        Assert.Equal(["下絵", "線画"], doc.Layers.Select(l => l.Name));
        Assert.Equal(0.35, doc.Layers[0].Opacity, 3);
    });

    [Fact]
    public void Brushes_have_kinds_and_can_be_rearranged()
    {
        var presets = BrushLibrary.Load();
        Assert.Equal(BrushKind.Pen, presets.Single(p => p.Name == "鉛筆 2B").DefaultKind);
        Assert.Equal(BrushKind.Brush, presets.Single(p => p.Name == "筆").DefaultKind);
        var eraser = presets.Single(p => p.Name == "消しゴム");
        Assert.True(eraser.IsEraser);
        Assert.Equal(BrushKind.Eraser, eraser.DefaultKind);

        // 並べ替えた順にする。並びにない・もうないブラシは無視して、残りは元の順で後ろへ
        var arranged = BrushLibrary.Arrange(presets, ["筆", "なくなったブラシ", "ペン"]);
        Assert.Equal(["筆", "ペン"], arranged.Take(2).Select(p => p.Name));
        Assert.Equal(presets.Count, arranged.Count);
        Assert.Equal(presets.Where(p => p.Name is not ("筆" or "ペン")).Select(p => p.Name), arranged.Skip(2).Select(p => p.Name));
        Assert.Equal(presets.Select(p => p.Name), BrushLibrary.Arrange(presets, []).Select(p => p.Name));
    }
}
