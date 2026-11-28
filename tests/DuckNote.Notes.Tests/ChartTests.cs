using DuckNote.Notes.Charts;

namespace DuckNote.Notes.Tests;

/// <summary>Il grafico del wizard: il testo (vecchio e nuovo), la bozza, l'impaginazione.</summary>
public class ChartTests
{
    [Fact]
    public void The_new_headers_round_trip_and_an_old_chart_still_reads()
    {
        ChartSpec spec = ChartSpec.Create(ChartShape.HBars, "Spazio sui dischi", "GB", "Viola", showValues: false,
            [new ChartPoint("nas uno", 1200.5), new ChartPoint("backup", 300)]);
        string text = spec.Write();
        ChartSpec again = ChartSpec.Read(text);

        Assert.Contains("tipo: barre orizzontali", text);
        Assert.Contains("colore: viola", text);
        Assert.Contains("valori: no", text);
        Assert.Contains("nas uno 1200.5", text);
        Assert.Equal(ChartShape.HBars, again.Shape);
        Assert.Equal("Spazio sui dischi", again.Title);
        Assert.Equal("GB", again.Unit);
        Assert.Equal("Purple", again.Color);
        Assert.False(again.ShowValues);
        Assert.Equal([("nas uno", 1200.5), ("backup", 300.0)], again.Points.Select(point => (point.Label, point.Value)));

        // il grafico di prima: colonne blu coi valori
        ChartSpec old = ChartSpec.Read(ChartSpec.Example);
        Assert.Equal(ChartShape.Bars, old.Shape);
        Assert.Equal("Blue", old.Color);
        Assert.True(old.ShowValues);
        Assert.Equal(3, old.Points.Count);
    }

    [Theory]
    [InlineData("barre", ChartShape.Bars)]
    [InlineData("barre orizzontali", ChartShape.HBars)]
    [InlineData("Linea", ChartShape.Line)]
    [InlineData("area", ChartShape.Area)]
    [InlineData("torta", ChartShape.Pie)]
    [InlineData("ciambella", ChartShape.Donut)]
    [InlineData("qualcosa", ChartShape.Bars)]
    public void Every_shape_has_its_word(string word, ChartShape shape)
    {
        Assert.Equal(shape, ChartSpec.ShapeOf(word));
        Assert.Equal(shape, ChartSpec.Read($"tipo: {ChartSpec.WordOf(shape)}\nx 1").Shape);
    }

    [Fact]
    public void A_row_without_a_label_still_writes_a_readable_line()
    {
        string text = ChartSpec.Create(ChartShape.Bars, "", "", "Blue", true, [new ChartPoint("", 4)]).Write();
        Assert.Equal(("Valore 1", 4.0), ChartSpec.Read(text).Points.Select(point => (point.Label, point.Value)).Single());
    }

    [Theory]
    [InlineData("12", 12.0)]
    [InlineData("12,5", 12.5)]
    [InlineData("12.5", 12.5)]
    [InlineData("1.200", 1200.0)]
    [InlineData("12.000", 12000.0)]
    [InlineData("1.200,5", 1200.5)]
    [InlineData("1,200,000", 1200000.0)]
    [InlineData("45%", 45.0)]
    [InlineData("12 ms", 12.0)]
    [InlineData("-3", -3.0)]
    public void Numbers_are_read_the_way_people_write_them(string text, double expected) =>
        Assert.Equal(expected, ChartDraft.ParseNumber(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("ms 12")]
    public void Words_are_not_numbers(string text) => Assert.Null(ChartDraft.ParseNumber(text));

    [Fact]
    public void Rows_pasted_from_a_sheet_replace_the_empty_ones()
    {
        ChartDraft draft = ChartDraft.Blank();
        int added = draft.Paste("Host\tMs\ngateway\t3\nnas;12,5\ndns pubblico 27\nmail, 1.200\n\nsenza numero\n");

        Assert.Equal(4, added);
        Assert.Equal([("gateway", "3"), ("nas", "12,5"), ("dns pubblico", "27"), ("mail", "1.200")], draft.Rows.Select(row => (row.Label, row.Value)));
        Assert.Equal([3.0, 12.5, 27.0, 1200.0], draft.ToSpec().Points.Select(point => point.Value));
    }

    [Fact]
    public void A_wrong_value_is_flagged_and_left_out()
    {
        ChartDraft draft = ChartDraft.From("tipo: linea\ngennaio 3\nfebbraio 5");
        draft.Rows.Add(new ChartDraftRow { Label = "marzo", Value = "tanti" });

        Assert.True(draft.Rows[^1].IsWrong);
        Assert.Equal(2, draft.Ready);
        Assert.Equal(ChartShape.Line, ChartSpec.Read(draft.ToText()).Shape);
        Assert.Equal(2, ChartSpec.Read(draft.ToText()).Points.Count);
    }

    [Theory]
    [InlineData(27, 30, 10)]
    [InlineData(4, 4, 1)]
    [InlineData(950, 1000, 250)]
    [InlineData(0.37, 0.4, 0.1)]
    [InlineData(12000, 12500, 2500)]
    public void Axes_end_on_round_numbers(double max, double top, double step)
    {
        ChartLayout.Axis axis = ChartLayout.Axis.Of(max);
        Assert.Equal(top, axis.Top, 6);
        Assert.Equal(step, axis.Step, 6);
        Assert.InRange(axis.Count, 3, 5);
    }

    [Theory]
    [InlineData(1234.5, "", "1.234,5")]
    [InlineData(12, "ms", "12 ms")]
    [InlineData(45, "%", "45%")]
    [InlineData(0.333, "", "0,33")]
    [InlineData(-2, "", "-2")]
    public void Numbers_are_written_the_italian_way(double value, string unit, string expected) =>
        Assert.Equal(expected, ChartLayout.Format(value, unit));

    [Fact]
    public void One_series_is_one_colour_and_bars_stay_thin()
    {
        ChartSpec spec = ChartSpec.Create(ChartShape.Bars, "Risposta", "ms", "Green", true,
            [new ChartPoint("a", 3), new ChartPoint("b", 12), new ChartPoint("c", 27)]);
        ChartPicture picture = ChartLayout.Build(spec, 900, 300);
        List<ChartBar> bars = [.. picture.Marks.OfType<ChartBar>()];

        Assert.Equal(3, bars.Count);
        Assert.All(bars, bar => Assert.Equal("s6", bar.Ink));
        Assert.All(bars, bar => Assert.True(bar.Width <= ChartLayout.MostColumn));
        // la piu' alta arriva fino in cima, le altre in proporzione, tutte sulla stessa base
        Assert.Single(bars.Select(bar => bar.Y + bar.Height).Distinct());
        Assert.Equal(27.0 / 3, bars[2].Height / bars[0].Height, 3);
        // coi valori scritti niente griglia
        Assert.DoesNotContain(picture.Marks.OfType<ChartRule>(), rule => rule.Ink == "grid");
        Assert.Contains(picture.Marks.OfType<ChartText>(), text => text.Text == "27 ms");
    }

    [Fact]
    public void Without_values_the_axis_speaks()
    {
        ChartSpec spec = ChartSpec.Create(ChartShape.Bars, "", "", "Blue", showValues: false, [new ChartPoint("a", 27), new ChartPoint("b", 3)]);
        ChartPicture picture = ChartLayout.Build(spec, 400, 240);

        Assert.Equal(ChartLayout.Axis.Of(27).Count, picture.Marks.OfType<ChartRule>().Count(rule => rule.Ink == "grid"));
        Assert.Contains(picture.Marks.OfType<ChartText>(), text => text.Text == "30" && text.Ink == "tertiary");
        Assert.DoesNotContain(picture.Marks.OfType<ChartText>(), text => text.Text == "27");
    }

    [Fact]
    public void A_line_labels_only_the_last_point_and_the_highest()
    {
        ChartSpec spec = ChartSpec.Create(ChartShape.Area, "", "", "Blue", true,
            [new ChartPoint("1", 5), new ChartPoint("2", 9), new ChartPoint("3", 4), new ChartPoint("4", 6)]);
        ChartPicture picture = ChartLayout.Build(spec, 500, 260);

        Assert.Single(picture.Marks.OfType<ChartArea>());
        Assert.Single(picture.Marks.OfType<ChartLine>());
        Assert.Equal(4, picture.Marks.OfType<ChartDot>().Count());
        Assert.Equal(["6", "9"], picture.Marks.OfType<ChartText>().Where(text => text.Ink == "label").Select(text => text.Text).Order());
    }

    [Fact]
    public void More_than_six_slices_fold_into_other()
    {
        List<ChartPoint> points = [.. Enumerable.Range(1, 9).Select(i => new ChartPoint($"p{i}", i))];
        List<(string Label, double Value, string Ink)> parts = ChartLayout.Parts(points);

        Assert.Equal(6, parts.Count);
        Assert.Equal(["p9", "p8", "p7", "p6", "p5", "Altro"], parts.Select(part => part.Label));
        Assert.Equal(1 + 2 + 3 + 4, parts[^1].Value);
        Assert.Equal(["s1", "s2", "s3", "s4", "s5", "other"], parts.Select(part => part.Ink));
    }

    [Fact]
    public void A_donut_shows_the_total_in_the_middle_and_a_legend_with_shares()
    {
        ChartSpec spec = ChartSpec.Create(ChartShape.Donut, "Traffico", "GB", "Blue", true,
            [new ChartPoint("web", 30), new ChartPoint("posta", 10), new ChartPoint("backup", 60)]);
        ChartPicture picture = ChartLayout.Build(spec, 520, 260);
        List<ChartSlice> slices = [.. picture.Marks.OfType<ChartSlice>()];

        Assert.Equal(3, slices.Count);
        Assert.All(slices, slice => Assert.True(slice.Inner > 0));
        Assert.Equal(Math.PI * 2, slices.Sum(slice => slice.Sweep), 6);
        Assert.Contains(picture.Marks.OfType<ChartText>(), text => text.Text == "100 GB" && text.Bold);
        Assert.Contains(picture.Marks.OfType<ChartText>(), text => text.Text == "60 GB · 60%");
        Assert.Equal(3, picture.Marks.OfType<ChartSwatch>().Count());
    }

    [Theory]
    [InlineData(ChartShape.Bars)]
    [InlineData(ChartShape.HBars)]
    [InlineData(ChartShape.Line)]
    [InlineData(ChartShape.Area)]
    [InlineData(ChartShape.Pie)]
    [InlineData(ChartShape.Donut)]
    public void Every_mark_stays_inside_the_frame(ChartShape shape)
    {
        ChartSpec spec = ChartSpec.Create(shape, "Titolo", "ms", "Blue", true,
            [.. Enumerable.Range(1, 12).Select(i => new ChartPoint($"etichetta {i}", i * 7.5))]);

        foreach ((double w, double h) in new[] { (320.0, 180.0), (640.0, 300.0), (200.0, 260.0) })
        {
            ChartPicture picture = ChartLayout.Build(spec, w, h);

            foreach (ChartMark mark in picture.Marks)
            {
                (double x1, double y1, double x2, double y2) = mark switch
                {
                    ChartBar bar => (bar.X, bar.Y, bar.X + bar.Width, bar.Y + bar.Height),
                    ChartDot dot => (dot.X - dot.Radius, dot.Y - dot.Radius, dot.X + dot.Radius, dot.Y + dot.Radius),
                    ChartSlice slice => (slice.X - slice.Radius, slice.Y - slice.Radius, slice.X + slice.Radius, slice.Y + slice.Radius),
                    ChartRule rule => (Math.Min(rule.X1, rule.X2), Math.Min(rule.Y1, rule.Y2), Math.Max(rule.X1, rule.X2), Math.Max(rule.Y1, rule.Y2)),
                    _ => (0, 0, 0, 0)
                };

                Assert.InRange(x1, -0.01, w + 0.01);
                Assert.InRange(x2, -0.01, w + 0.01);
                Assert.InRange(y1, -0.01, h + 0.01);
                Assert.InRange(y2, -0.01, h + 0.01);
            }
        }
    }
}
