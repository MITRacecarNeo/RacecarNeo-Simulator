using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// A plot of a recording's values over its whole length: title and unit, a legend with each line's
/// value, and the lines over a value and a time axis. A cursor marks the shown time; pressing or
/// dragging moves it, and hovering reads the values elsewhere.
/// </summary>
public class TimePlot : VisualElement
{
    #region Constants
    /// <summary>
    /// Space left of the time axis for the value labels, and right of it (in panel pixels).
    /// </summary>
    public const float Left = 76;
    public const float Right = 12;

    /// <summary>
    /// Line colors by slot, checked for color-blind separation on the menu background.
    /// </summary>
    public static readonly Color32[] SlotColors =
    {
        new Color32(0x33, 0x8C, 0xED, 255),
        new Color32(0xE7, 0x66, 0x24, 255),
        new Color32(0x00, 0xA8, 0x88, 255),
    };

    private const float lineWidth = 2;

    /// <summary>
    /// Smallest value axis, in units of the last shown decimal, so noise does not fill the plot.
    /// </summary>
    private const float minSteps = 10;
    #endregion

    #region Public Interface
    /// <summary>
    /// Called with a time (in seconds from the start) when the pointer picks one.
    /// </summary>
    public event Action<float> Picked;

    public TimePlot(ReviewPlot shown, float length)
    {
        this.plot = shown;
        this.duration = length;
        this.AddToClassList("rv-plot");

        VisualElement head = new VisualElement();
        head.AddToClassList("rv-plot-head");
        head.Add(TimePlot.Text(shown.Title, "rcn-label", "rv-plot-title"));
        head.Add(TimePlot.Text(shown.Unit, "rcn-caption", "rcn-muted", "rv-plot-unit"));
        VisualElement key = new VisualElement();
        key.AddToClassList("rv-key");
        head.Add(key);
        foreach (ReviewSeries series in shown.Series)
        {
            VisualElement line = new VisualElement();
            line.AddToClassList("rv-key-line");
            key.Add(line);
            // A single line is named by the title
            if (shown.Series.Count > 1)
            {
                VisualElement swatch = new VisualElement();
                swatch.AddToClassList("rv-swatch");
                swatch.style.backgroundColor = (Color)TimePlot.SlotColors[series.Slot];
                line.Add(swatch);
                line.Add(TimePlot.Text(series.Name, "rcn-caption", "rcn-muted"));
            }
            Label value = TimePlot.Text("-", "rcn-caption", "rcn-numeric", "rv-value");
            this.values.Add(value);
            line.Add(value);
        }
        this.Add(head);

        this.area = new VisualElement();
        this.area.AddToClassList("rv-plot-area");
        this.area.generateVisualContent += this.Draw;
        this.Add(this.area);
        (this.low, this.high) = TimePlot.Axis(shown);
        this.area.Add(TimePlot.AxisLabel(this.high, 0));
        this.area.Add(TimePlot.AxisLabel(this.low, 100));

        this.cursor = new TimeCursor(this.area, length, time => this.Picked?.Invoke(time), this.Read);
    }

    /// <summary>
    /// Moves the cursor (in seconds from the start).
    /// </summary>
    public void Show(float time)
    {
        this.cursor.Show(time);
    }

    /// <summary>
    /// The value axis: the plot's own, else round ends around the data, with 0 kept in view unless
    /// the data stays far from it.
    /// </summary>
    public static (float Low, float High) Axis(ReviewPlot plot)
    {
        if (plot.Range.HasValue)
        {
            return plot.Range.Value;
        }
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        foreach (ReviewSeries series in plot.Series)
        {
            foreach (float value in series.Values)
            {
                if (!float.IsNaN(value) && !float.IsInfinity(value))
                {
                    low = Mathf.Min(low, value);
                    high = Mathf.Max(high, value);
                }
            }
        }
        if (high < low)
        {
            return (0, 1);
        }
        if (low > 0 && low < high / 2)
        {
            low = 0;
        }
        else if (high < 0 && high > low / 2)
        {
            high = 0;
        }
        float smallest = TimePlot.minSteps * Mathf.Pow(10, -plot.Digits);
        if (high - low < smallest)
        {
            float middle = (low + high) / 2;
            low = middle - smallest / 2;
            high = middle + smallest / 2;
        }
        float step = TimePlot.NiceStep((high - low) / 4);
        return (Mathf.Floor(low / step) * step, Mathf.Ceil(high / step) * step);
    }

    /// <summary>
    /// The smallest of 1, 2, or 5 times a power of ten that is at least a value.
    /// </summary>
    public static float NiceStep(float atLeast)
    {
        float power = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(atLeast)));
        float scaled = atLeast / power;
        return power * (scaled <= 1.0001f ? 1 : scaled <= 2.0001f ? 2 : scaled <= 5.0001f ? 5 : 10);
    }

    public static Label Text(string text, params string[] classes)
    {
        Label label = new Label(text);
        foreach (string each in classes)
        {
            label.AddToClassList(each);
        }
        return label;
    }
    #endregion

    private readonly ReviewPlot plot;
    private readonly float duration;
    private readonly float low;
    private readonly float high;
    private readonly List<Label> values = new List<Label>();
    private readonly VisualElement area;
    private readonly TimeCursor cursor;

    private void Read(float time)
    {
        for (int i = 0; i < this.values.Count; i++)
        {
            float value = this.plot.Series[i].At(time);
            this.values[i].text = float.IsNaN(value) ? "-" : value.ToString("F" + this.plot.Digits, CultureInfo.InvariantCulture);
        }
    }

    private static Label AxisLabel(float value, float top)
    {
        Label label = TimePlot.Text(value.ToString("0.###", CultureInfo.InvariantCulture), "rcn-caption", "rcn-muted", "rcn-numeric", "rv-axis");
        label.style.top = Length.Percent(top);
        return label;
    }

    private void Draw(MeshGenerationContext context)
    {
        Rect rect = this.area.contentRect;
        float width = rect.width - TimePlot.Left - TimePlot.Right;
        if (width <= 1 || rect.height <= 1)
        {
            return;
        }
        Painter2D painter = context.painter2D;
        float X(float time) => TimePlot.Left + Mathf.Clamp01(time / this.duration) * width;
        float Y(float value) => rect.height * (1 - Mathf.Clamp01((value - this.low) / (this.high - this.low)));

        painter.lineWidth = 1;
        painter.strokeColor = ThemeTokens.Steel;
        painter.BeginPath();
        foreach (float at in this.low < 0 && this.high > 0 ? new[] { this.low, 0, this.high } : new[] { this.low, this.high })
        {
            painter.MoveTo(new Vector2(TimePlot.Left, Y(at)));
            painter.LineTo(new Vector2(TimePlot.Left + width, Y(at)));
        }
        painter.Stroke();

        painter.lineWidth = TimePlot.lineWidth;
        painter.lineJoin = LineJoin.Round;
        int columns = Mathf.Max(1, (int)(width / 2));
        foreach (ReviewSeries series in this.plot.Series)
        {
            painter.strokeColor = TimePlot.SlotColors[series.Slot];
            painter.BeginPath();
            bool isDrawing = false;
            float last = 0;
            int i = 0;
            while (i < series.Times.Count)
            {
                if (float.IsNaN(series.Values[i]))
                {
                    isDrawing = false;
                    i++;
                    continue;
                }
                // The lowest and highest sample of each column, in time order, keep short spikes
                int column = (int)(series.Times[i] / this.duration * columns);
                int first = i;
                int least = i;
                int most = i;
                while (i < series.Times.Count && !float.IsNaN(series.Values[i]) && (int)(series.Times[i] / this.duration * columns) == column)
                {
                    least = series.Values[i] < series.Values[least] ? i : least;
                    most = series.Values[i] > series.Values[most] ? i : most;
                    i++;
                }
                isDrawing &= series.Times[first] - last <= ReviewSeries.MaxGap;
                foreach (int at in least == most ? new[] { least } : new[] { Math.Min(least, most), Math.Max(least, most) })
                {
                    Vector2 point = new Vector2(X(series.Times[at]), Y(series.Values[at]));
                    if (isDrawing)
                    {
                        painter.LineTo(point);
                    }
                    else
                    {
                        painter.MoveTo(point);
                        isDrawing = true;
                    }
                }
                last = series.Times[i - 1];
            }
            painter.Stroke();
        }
    }
}
