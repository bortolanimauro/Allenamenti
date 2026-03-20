using TestGemini.Models;
using System.Globalization;

namespace TestGemini.Services;

public static class TrainingChartBuilder
{
    public const double ViewWidth = 980;
    public const double ViewHeight = 360;
    public const double PlotLeft = 70;
    public const double PlotRight = 950;
    public const double PlotTop = 30;
    public const double PlotBottom = 300;

    public static TrainingChartData Build(IReadOnlyList<TrainingSessionPlanRow> rows)
    {
        if (rows.Count == 0)
        {
            return new TrainingChartData([], [], []);
        }

        var ordered = rows
            .OrderBy(row => row.SessionDate)
            .ThenBy(row => row.SessionNumber)
            .ToArray();

        var maxArrows = ordered.Max(row => Math.Max(row.TotalArrows, row.ForceArrows + row.BalanceArrows + row.ObjectiveArrows));
        maxArrows = Math.Max(10, maxArrows);

        var xRange = PlotRight - PlotLeft;
        var yRange = PlotBottom - PlotTop;

        var points = new List<TrainingChartPoint>(ordered.Length);
        for (var index = 0; index < ordered.Length; index++)
        {
            var row = ordered[index];
            var x = ordered.Length == 1
                ? PlotLeft + xRange / 2
                : PlotLeft + xRange * index / (ordered.Length - 1);

            var forceCum = row.ForceArrows;
            var balanceCum = row.ForceArrows + row.BalanceArrows;
            var objectiveCum = row.ForceArrows + row.BalanceArrows + row.ObjectiveArrows;

            var yForceCum = PlotBottom - forceCum * (yRange / maxArrows);
            var yBalanceCum = PlotBottom - balanceCum * (yRange / maxArrows);
            var yObjectiveCum = PlotBottom - objectiveCum * (yRange / maxArrows);
            var yTotal = PlotBottom - row.TotalArrows * (yRange / maxArrows);

            points.Add(new TrainingChartPoint(
                X: Math.Round(x),
                YForceCum: Math.Round(yForceCum),
                YBalanceCum: Math.Round(yBalanceCum),
                YObjectiveCum: Math.Round(yObjectiveCum),
                YForceLine: Math.Round(yForceCum),
                YBalanceLine: Math.Round(yBalanceCum),
                YObjectiveLine: Math.Round(yObjectiveCum),
                YTotalLine: Math.Round(yTotal),
                Label: row.SessionDate.ToString("dd/MM")));
        }

        var ticks = new List<TrainingAxisTick>();
        const int stepCount = 6;
        for (var index = 0; index <= stepCount; index++)
        {
            var value = maxArrows * index / stepCount;
            var y = PlotBottom - value * (yRange / maxArrows);
            ticks.Add(new TrainingAxisTick(Math.Round(y), value.ToString(CultureInfo.InvariantCulture)));
        }

        return new TrainingChartData(points, ticks, BuildPhases());
    }

    private static List<TrainingPhaseBand> BuildPhases()
    {
        var xRange = PlotRight - PlotLeft;
        var boundaryOne = PlotLeft + xRange / 3;
        var boundaryTwo = PlotLeft + xRange * 2 / 3;

        return
        [
            new TrainingPhaseBand(
                StartX: Math.Round(PlotLeft),
                Width: Math.Round(boundaryOne - PlotLeft),
                LabelX: Math.Round((PlotLeft + boundaryOne) / 2),
                Label: "Fase iniziale",
                CssClass: "phase-band-initial"),
            new TrainingPhaseBand(
                StartX: Math.Round(boundaryOne),
                Width: Math.Round(boundaryTwo - boundaryOne),
                LabelX: Math.Round((boundaryOne + boundaryTwo) / 2),
                Label: "Fase centrale",
                CssClass: "phase-band-central"),
            new TrainingPhaseBand(
                StartX: Math.Round(boundaryTwo),
                Width: Math.Round(PlotRight - boundaryTwo),
                LabelX: Math.Round((boundaryTwo + PlotRight) / 2),
                Label: "Fase finale",
                CssClass: "phase-band-final")
        ];
    }

    public static string BuildPolyline(IEnumerable<(double X, double Y)> points)
    {
        return string.Join(' ', points.Select(point => $"{Svg(point.X)},{Svg(point.Y)}"));
    }

    public static string BuildAreaPath(
        IReadOnlyList<TrainingChartPoint> points,
        Func<TrainingChartPoint, double> upper,
        Func<TrainingChartPoint, double> lower)
    {
        if (points.Count == 0)
        {
            return string.Empty;
        }

        var topPathInvariant = string.Join(" ", points.Select(point => $"L {Svg(point.X)} {Svg(upper(point))}"));
        var bottomPath = string.Join(" ", points.Reverse().Select(point => $"L {Svg(point.X)} {Svg(lower(point))}"));
        var first = points[0];

        return $"M {Svg(first.X)} {Svg(lower(first))} {topPathInvariant} {bottomPath} Z";
    }

    public static string Svg(double value)
    {
        return value.ToString("0", CultureInfo.InvariantCulture);
    }
}

public sealed record TrainingChartPoint(
    double X,
    double YForceCum,
    double YBalanceCum,
    double YObjectiveCum,
    double YForceLine,
    double YBalanceLine,
    double YObjectiveLine,
    double YTotalLine,
    string Label);

public sealed record TrainingAxisTick(double Y, string Label);

public sealed record TrainingPhaseBand(double StartX, double Width, double LabelX, string Label, string CssClass);

public sealed record TrainingChartData(List<TrainingChartPoint> Points, List<TrainingAxisTick> Ticks, List<TrainingPhaseBand> Phases);
