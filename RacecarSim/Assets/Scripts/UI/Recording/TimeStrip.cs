using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// One line of a recording's timeline on TimePlot's time axis: a topic's messages as bars, or the
/// car's localization state as labeled spans.
/// </summary>
public class TimeStrip : VisualElement
{
    #region Constants
    /// <summary>
    /// Gap between two spans, and the narrowest span or bar (in panel pixels).
    /// </summary>
    private const float gap = 2;
    private const float minBar = 2;
    #endregion

    #region Public Interface
    /// <summary>
    /// Called with a time (in seconds from the start) when the pointer picks one.
    /// </summary>
    public event Action<float> Picked;

    /// <summary>
    /// A topic's messages over time.
    /// </summary>
    public TimeStrip(float[] messageDensity, float length)
        : this(length)
    {
        this.density = messageDensity;
        this.generateVisualContent += this.DrawDensity;
    }

    /// <summary>
    /// The car's states over time.
    /// </summary>
    public TimeStrip(List<ReviewState> shown, float length)
        : this(length)
    {
        this.AddToClassList("rv-strip--states");
        foreach (ReviewState state in shown)
        {
            Label span = TimePlot.Text(state.Text, "rcn-caption", "rv-state");
            span.EnableInClassList("rv-state--lost", state.IsLost);
            span.pickingMode = PickingMode.Ignore;
            // Under the cursor lines
            this.Insert(0, span);
            this.spans.Add((span, state));
        }
        this.RegisterCallback<GeometryChangedEvent>(_ => this.PlaceSpans());
    }

    /// <summary>
    /// Moves the cursor (in seconds from the start).
    /// </summary>
    public void Show(float time)
    {
        this.cursor.Show(time);
    }
    #endregion

    private readonly float duration;
    private readonly float[] density;
    private readonly List<(Label Label, ReviewState State)> spans = new List<(Label Label, ReviewState State)>();
    private readonly TimeCursor cursor;

    private TimeStrip(float length)
    {
        this.duration = length;
        this.AddToClassList("rv-strip");
        this.cursor = new TimeCursor(this, length, time => this.Picked?.Invoke(time), _ => { });
    }

    private void PlaceSpans()
    {
        float width = this.contentRect.width - TimePlot.Left - TimePlot.Right;
        foreach ((Label label, ReviewState state) in this.spans)
        {
            float span = Mathf.Max((state.To - state.From) / this.duration * width - TimeStrip.gap, TimeStrip.minBar);
            label.style.left = TimePlot.Left + state.From / this.duration * width;
            label.style.width = span;
            // A name that does not fit is left out; the state at the cursor shows beside the title
            float needed = label.MeasureTextSize(state.Text, 0, MeasureMode.Undefined, 0, MeasureMode.Undefined).x + 16;
            label.text = needed <= span ? state.Text : string.Empty;
        }
    }

    /// <summary>
    /// One rectangle a bar. Painter2D breaks up a fill of this many touching shapes.
    /// </summary>
    private void DrawDensity(MeshGenerationContext context)
    {
        int bars = 0;
        foreach (float each in this.density)
        {
            bars += each > 0 ? 1 : 0;
        }
        float width = this.contentRect.width - TimePlot.Left - TimePlot.Right;
        float height = this.contentRect.height;
        if (bars == 0 || width <= 0)
        {
            return;
        }

        MeshWriteData mesh = context.Allocate(bars * 4, bars * 6);
        float bar = width / this.density.Length;
        ushort corner = 0;
        for (int i = 0; i < this.density.Length; i++)
        {
            if (this.density[i] <= 0)
            {
                continue;
            }
            float left = TimePlot.Left + i * bar;
            float right = left + Mathf.Max(bar, TimeStrip.minBar);
            float top = height - Mathf.Max(this.density[i] * height, TimeStrip.minBar);
            foreach (Vector2 point in new[] { new Vector2(left, height), new Vector2(left, top), new Vector2(right, top), new Vector2(right, height) })
            {
                mesh.SetNextVertex(new Vertex { position = new Vector3(point.x, point.y, Vertex.nearZ), tint = TimePlot.SlotColors[0] });
            }
            foreach (int index in new[] { 0, 1, 2, 0, 2, 3 })
            {
                mesh.SetNextIndex((ushort)(corner + index));
            }
            corner += 4;
        }
    }
}
