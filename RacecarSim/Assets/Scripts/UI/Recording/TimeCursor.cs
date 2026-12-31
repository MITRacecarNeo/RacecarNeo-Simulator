using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// The time cursor over an area with TimePlot's time axis: a line at the shown time, a fainter one
/// under the pointer, and picking a time by pressing or dragging.
/// </summary>
public class TimeCursor
{
    /// <param name="picked">Receives a picked time (in seconds).</param>
    /// <param name="shown">Receives the time to show values for: under the pointer, else the shown time.</param>
    public TimeCursor(VisualElement axisArea, float length, Action<float> picked, Action<float> shown)
    {
        this.area = axisArea;
        this.duration = length;
        this.read = shown;
        this.hoverLine = TimeCursor.Line("rv-hover");
        this.hoverLine.style.display = DisplayStyle.None;
        this.area.Add(this.hoverLine);
        this.line = TimeCursor.Line("rv-cursor");
        this.area.Add(this.line);
        this.area.RegisterCallback<GeometryChangedEvent>(_ => this.Place(this.line, this.time));
        this.area.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.button == 0)
            {
                this.area.CapturePointer(evt.pointerId);
                picked(this.TimeOf(evt.localPosition.x));
                evt.StopPropagation();
            }
        });
        this.area.RegisterCallback<PointerMoveEvent>(evt =>
        {
            this.hover = this.TimeOf(evt.localPosition.x);
            this.hoverLine.style.display = DisplayStyle.Flex;
            this.Place(this.hoverLine, this.hover.Value);
            this.read(this.hover.Value);
            if (this.area.HasPointerCapture(evt.pointerId))
            {
                picked(this.hover.Value);
            }
        });
        this.area.RegisterCallback<PointerUpEvent>(evt => this.area.ReleasePointer(evt.pointerId));
        this.area.RegisterCallback<PointerLeaveEvent>(_ =>
        {
            this.hover = null;
            this.hoverLine.style.display = DisplayStyle.None;
            this.read(this.time);
        });
    }

    /// <summary>
    /// Moves the cursor (in seconds from the start).
    /// </summary>
    public void Show(float shown)
    {
        this.time = shown;
        this.Place(this.line, shown);
        this.read(this.hover ?? shown);
    }

    private readonly VisualElement area;
    private readonly float duration;
    private readonly Action<float> read;
    private readonly VisualElement line;
    private readonly VisualElement hoverLine;
    private float time;
    private float? hover;

    private float Width { get { return this.area.contentRect.width - TimePlot.Left - TimePlot.Right; } }

    private static VisualElement Line(string style)
    {
        VisualElement line = new VisualElement { pickingMode = PickingMode.Ignore };
        line.AddToClassList(style);
        return line;
    }

    private float TimeOf(float x)
    {
        return this.Width > 0 ? Mathf.Clamp01((x - TimePlot.Left) / this.Width) * this.duration : 0;
    }

    private void Place(VisualElement shown, float at)
    {
        if (this.Width > 0)
        {
            shown.style.translate = new Translate(TimePlot.Left + at / this.duration * this.Width, 0);
        }
    }
}
